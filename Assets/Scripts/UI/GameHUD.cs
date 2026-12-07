using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The whole in-game interface, built in code on top of UIKit.
public class GameHUD : MonoBehaviour
{
    static GameHUD instance;

    Canvas canvas;
    RectTransform root, combatRoot;
    CanvasGroup combatGroup;

    // vitals
    Image healthFill, healthGhost, staminaFill, emblemField, emblemCharge, vignette;
    TextMeshProUGUI healthText, heroName;
    float ghost = 1f, vignetteAlpha;
    RectTransform healthFrame;

    // objective / score
    TextMeshProUGUI objectiveText, scoreText, comboText, lastStandStatus;
    RectTransform eventRoot,eventMarker;
    TextMeshProUGUI eventTitle,eventDetail,eventTarget;
    Image objectiveIcon, objectiveFrame, comboBar, gateFill;
    TextMeshProUGUI hordeTierLabel;
    RectTransform gateRow, objectivePlaque;
    TextMeshProUGUI gateLabel;
    float gateWarningUntil;
    RectTransform bossRoot;
    Image bossFill;
    TextMeshProUGUI bossName;

    // weapons
    Image swordSlot, bowSlot;
    TextMeshProUGUI arrowText;
    Image crosshair, hitmarker;
    float hitmarkerTimer;

    // feedback
    RectTransform bannerRoot, toastRoot, feedRoot;
    CanvasGroup breachMatte;
    TextMeshProUGUI bannerTitle, bannerSub, fpsText, hintText;
    CanvasGroup hintPanel;
    float bannerTimer, bannerDuration, hintTimer = 14f;
    readonly List<(RectTransform rt, float born, float life)> transients = new List<(RectTransform, float, float)>();
    readonly List<Image> threatPool = new List<Image>();
    readonly List<(RectTransform root, Image fill)> barPool = new List<(RectTransform, Image)>();
    readonly List<(TextMeshProUGUI t, Vector3 world, float born)> numbers = new List<(TextMeshProUGUI, Vector3, float)>();

    // menus
    UIPage pausePage, settingsPage, helpPage, endPage;
    RectTransform shade;

    PlayerHealth playerHealth;
    PlayerControlSpeed player;
    GameManager gm;
    Camera cam;
    float fpsTimer; int fpsFrames;

    // ------------------------------------------------------------ static API (safe to call any time)

    public static void Banner(string title, string subtitle, float duration)
    {
        if (instance == null || instance.gm?.Outer?.Cinematic == true ||
            (instance.gm != null && instance.gm.Mode == GameMode.DefendTheCastle &&
            Time.time < instance.gateWarningUntil)) return;
        instance.bannerTitle.text = title;
        instance.bannerSub.text = subtitle;
        instance.bannerTitle.color = instance.gm != null && instance.gm.Mode == GameMode.EndlessHorde
            ? HordeDirector.Pressure(instance.gm.Wave).Accent : UIKit.Gold;
        instance.bannerSub.gameObject.SetActive(!string.IsNullOrEmpty(subtitle));
        instance.bannerDuration = instance.bannerTimer = duration;
        instance.bannerRoot.gameObject.SetActive(true);
    }

    internal static void BeginSiegeBreach()
    {
        if (instance == null) return;
        instance.bannerRoot.gameObject.SetActive(false);
    }

    internal static void GateWarning()
    {
        if (instance == null) return;
        Banner("THE KEEP GATE IS UNDER ATTACK!", "Intercept the breachers", 2.2f);
        instance.gateWarningUntil = Time.time + 2.2f;
    }

    internal static void BeginDawn()
    {
        if (instance != null) instance.bannerTimer = Mathf.Min(instance.bannerTimer, .25f);
    }

    public static void Announce(string text, Color color) => Toast(text, color, "skull", 2.8f, 40);

    public static void Toast(string text, Color color, string icon = null, float life = 1.8f, float size = 30, bool wrap = false)
    {
        if (instance == null) return;
        // don't stack identical messages
        foreach (var tr in instance.transients)
            if (tr.rt != null && tr.rt.parent == instance.toastRoot && tr.rt.GetComponentInChildren<TextMeshProUGUI>().text == text) return;
        var plate = UIKit.Img(instance.toastRoot, "panel_dark", Color.white, "Notification");
        const float edge = 20f, iconSize = 34f;
        float inset = edge + (icon == null ? 0f : iconSize + 12f);
        // Keep the center column clear of the equipment and kill feed. Measure
        // the label at its actual width so multiline tips grow their background.
        float maxWidth = Mathf.Min(wrap ? 800f : 750f, instance.combatRoot.rect.width * .46f);
        var t = UIKit.Text(plate.transform, text, size, color, TextAlignmentOptions.MidlineLeft);
        if (t.preferredWidth + inset + edge > maxWidth) t.fontSize = Mathf.Min(size, 28f);
        float width = Mathf.Min(maxWidth, Mathf.Max(180f, Mathf.Ceil(t.preferredWidth) + inset + edge + 2f));
        float textHeight = t.GetPreferredValues(text, Mathf.Max(1f, width - inset - edge), Mathf.Infinity).y;
        plate.Layout(Mathf.Ceil(Mathf.Max(icon == null ? 0f : iconSize, textHeight)) + 20f, width);
        t.rectTransform.Fill();
        t.rectTransform.offsetMin = new Vector2(inset, 8f);
        t.rectTransform.offsetMax = new Vector2(-edge, -8f);
        if (icon != null)
            UIKit.Icon(plate.transform, icon, iconSize).rectTransform.Place(new Vector2(0, .5f),
                new Vector2(0, .5f), new Vector2(edge, 0), new Vector2(iconSize, iconSize));
        instance.transients.Add((plate.rectTransform, Time.unscaledTime, life));
    }

    // ---- boon choice: three parchment cards, time frozen until one is picked
    RectTransform boonRoot;
    public static bool BoonsOpen => instance != null && instance.boonRoot != null;
    System.Action<BoonId> boonCallback;
    Boons.Def[] boonChoices;

    public static void ShowBoons(Boons.Def[] choices, System.Action<BoonId> onPick)
    {
        if (instance == null) { onPick?.Invoke(choices[0].id); return; }
        instance.BuildBoonCards(choices, onPick);
    }

    /// <summary>Picks a card as if clicked (used by the automated tests).</summary>
    public static void DebugPickBoon(int index)
    {
        if (instance == null || instance.boonChoices == null) return;
        instance.PickBoon(instance.boonChoices[Mathf.Clamp(index, 0, instance.boonChoices.Length - 1)].id);
    }

    void BuildBoonCards(Boons.Def[] choices, System.Action<BoonId> onPick)
    {
        if (boonRoot != null) Destroy(boonRoot.gameObject);
        bannerRoot.gameObject.SetActive(false);   // the cards take centre stage
        boonCallback = onPick;
        boonChoices = choices;
        boonRoot = UIKit.Rect("Boons", root).Fill();
        var dim = UIKit.Img(boonRoot, null, new Color(0.02f, 0.01f, 0.01f, 0.65f), "Dim");
        dim.rectTransform.Fill(); dim.raycastTarget = true;
        var title = UIKit.Text(boonRoot, gm!=null&&gm.Mode==GameMode.EndlessHorde?$"WAVE {gm.Wave} SURVIVED • CHOOSE YOUR POWER":"Choose a Boon", 48, UIKit.Gold, TextAlignmentOptions.Center, true);
        title.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 330), new Vector2(1200, 90));
        var row = UIKit.HList(boonRoot, 40);
        ((RectTransform)row.transform).Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -20), new Vector2(1300, 460));
        row.childForceExpandWidth = false; row.childControlWidth = false;
        var hint=UIKit.Text(boonRoot,"Choose 1 of 3 • Matching powers strengthen your build • 1 / 2 / 3 to select",26,UIKit.Parchment,TextAlignmentOptions.Center);
        hint.rectTransform.Place(new Vector2(.5f,.5f),new Vector2(.5f,.5f),new Vector2(0,-315),new Vector2(1300,60));
        int cardIndex=0;
        foreach (var def in choices)
        {
            var card = UIKit.Img(row.transform, "panel_parchment", Color.white, "Boon " + def.name);
            card.raycastTarget = true;
            card.rectTransform.sizeDelta = new Vector2(380, 460);
            card.Layout(460, 380);
            var icon = UIKit.Icon(card.transform, def.icon, 120);
            icon.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -40), new Vector2(120, 120));
            var name = UIKit.Text(card.transform, def.name, 32, UIKit.Ink, TextAlignmentOptions.Center, true);
            name.fontSharedMaterial = name.font.material;
            name.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -180), new Vector2(340, 56));
            var desc = UIKit.Text(card.transform, def.description, 25, UIKit.Ink, TextAlignmentOptions.Top);
            desc.fontSharedMaterial = desc.font.material;
            desc.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -244), new Vector2(320, 150));
            int owned = Boons.Stacks(def.id);
            if (owned > 0||Boons.HasSynergy(def.id)||Boons.IsSignature(def.id))
            {
                string label=owned>0?$"UPGRADE → RANK {owned+1}":Boons.HasSynergy(def.id)?"BUILD SYNERGY":"SIGNATURE POWER";
                var have = UIKit.Text(card.transform, label, 21, new Color(0.45f, 0.1f, 0.08f), TextAlignmentOptions.Bottom);
                have.fontSharedMaterial = have.font.material;
                have.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 30), new Vector2(320, 34));
            }
            var b = card.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            if(cardIndex++==0)b.Select();
            var id = def.id;
            b.onClick.AddListener(() => PickBoon(id));
            card.gameObject.AddComponent<UIHoverFx>().hoverScale = 1.06f;
        }
    }

    void PickBoon(BoonId id)
    {
        if (boonRoot != null) Destroy(boonRoot.gameObject);
        boonRoot = null;
        boonChoices = null;
        var cb = boonCallback;
        boonCallback = null;
        cb?.Invoke(id);
        RefreshBoonStrip();
    }

    RectTransform boonStrip;

    void RefreshBoonStrip()
    {
        if (boonStrip == null)
        {
            var h = UIKit.HList(combatRoot, 6, TextAnchor.UpperLeft);
            boonStrip = (RectTransform)h.transform;
            boonStrip.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(170, -150), new Vector2(600, 40));
            h.childForceExpandWidth = false; h.childControlWidth = false;
        }
        foreach (Transform c in boonStrip) Destroy(c.gameObject);
        foreach (var (def, n) in Boons.Owned)
        {
            var slot = UIKit.Img(boonStrip, "slot", Color.white, def.name);
            slot.rectTransform.sizeDelta = new Vector2(40, 40);
            var i = UIKit.Icon(slot.transform, def.icon, 30);
            i.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(30, 30));
            if (n > 1)
            {
                var t = UIKit.Text(slot.transform, n.ToString(), 18, UIKit.Gold, TextAlignmentOptions.BottomRight);
                t.rectTransform.Fill(1);
            }
        }
    }

    public static void HitMarker(bool headshot)
    {
        if (instance == null) return;
        instance.hitmarkerTimer = headshot ? 0.35f : 0.2f;
        instance.hitmarker.color = headshot ? new Color(1f, 0.3f, 0.2f) : Color.white;
        if (headshot) Toast("Headshot!", new Color(1f, 0.45f, 0.3f), "arrow", 1.1f, 28);
    }

    // ------------------------------------------------------------ build

    void Awake()
    {
        instance = this;
        canvas = UIKit.Canvas("HUD Canvas", 10);
        canvas.transform.SetParent(transform, false);
        root = (RectTransform)canvas.transform;
        combatRoot = UIKit.Rect("Combat HUD", root).Fill();
        combatGroup = combatRoot.gameObject.AddComponent<CanvasGroup>();

        BuildVignette();
        BuildVitals();
        BuildObjective();
        BuildBossBar();
        BuildWeapons();
        BuildCrosshair();
        BuildFeedback();
        BuildMenus();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        EnemyController.Damaged -= OnEnemyDamaged;
        if (gm != null) { gm.Killed -= OnKilled; gm.MatchEnded -= OnMatchEnded; gm.PauseChanged -= OnPauseChanged; }
        if (playerHealth != null) playerHealth.Damaged -= OnPlayerDamaged;
    }

    void Start()
    {
        cam = Camera.main;
        var p = GameObject.FindWithTag("Player");
        if (p != null) { playerHealth = p.GetComponent<PlayerHealth>(); player = p.GetComponent<PlayerControlSpeed>(); }
        gm = GameManager.instance;
        if (gm != null) { gm.Killed += OnKilled; gm.MatchEnded += OnMatchEnded; gm.PauseChanged += OnPauseChanged; }
        if (playerHealth != null) playerHealth.Damaged += OnPlayerDamaged;
        EnemyController.Damaged += OnEnemyDamaged;
        if (gm != null) objectiveIcon.sprite = UIKit.Sprite("icon_" + (gm.Mode == GameMode.DefendTheCastle ? "swords" : gm.Mode == GameMode.EndlessHorde ? "horde" : "hourglass"));
        if (gm != null && gm.Mode == GameMode.DefendTheCastle)
        {
            objectiveIcon.gameObject.SetActive(false);
            objectiveText.rectTransform.Fill(8);
            AlignSiegeObjective();
        }
        if (gm != null && gm.Mode == GameMode.LastStand) bossRoot.anchoredPosition = new Vector2(0f, -144f);
    }

    void BuildVignette()
    {
        vignette = UIKit.Img(combatRoot, "vignette", new Color(0.7f, 0f, 0f, 0f), "Damage Vignette");
        vignette.rectTransform.Fill();
    }

    void BuildVitals()
    {
        var group = UIKit.Rect("Vitals", combatRoot).Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(30, -26), new Vector2(760, 170));

        // heraldic shield in the player's colours
        emblemField = UIKit.Img(group, "emblem", Color.white, "Emblem");
        emblemField.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(128, 128));
        emblemField.preserveAspect = true;
        emblemCharge = UIKit.Img(emblemField.transform, "emblem_charge", Color.white, "Charge");
        emblemCharge.rectTransform.Place(new Vector2(.5f, .5f), new Vector2(.5f, .5f),
            new Vector2(0f, 8f), new Vector2(107f, 107f));
        emblemCharge.preserveAspect = true;
        var tab = GameSettings.TabardColors[Mathf.Clamp(GameSettings.Tabard, 0, GameSettings.TabardColors.Length - 1)].color;
        emblemField.color = tab;
        emblemCharge.sprite = ShieldHeraldry.ChargeSprite(GameSettings.Crest);
        emblemCharge.color = ShieldHeraldry.ChargeColor(GameSettings.Crest);
        Color crestEdge = ShieldHeraldry.ChargeEdge(GameSettings.Crest, tab);
        if (crestEdge.a > 0f)
        {
            var line = emblemCharge.gameObject.AddComponent<Outline>();
            line.effectColor = crestEdge;
            line.effectDistance = new Vector2(.85f, .85f);
        }
        emblemCharge.gameObject.SetActive(emblemCharge.sprite != null);

        heroName = UIKit.Text(group, GameSettings.HeroName, 30, UIKit.Gold, TextAlignmentOptions.BottomLeft, true);
        heroName.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(140, 0), new Vector2(560, 40));

        // health: trough, ghost (recent damage), fill, ornate frame on top
        healthFrame = UIKit.Rect("Health", group).Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(132, -42), new Vector2(480, 58));
        var trough = UIKit.Img(healthFrame, "bar_bg", Color.white, "Trough"); trough.rectTransform.Fill(); trough.rectTransform.offsetMin = new Vector2(30, 14); trough.rectTransform.offsetMax = new Vector2(-30, -14);
        healthGhost = BarFill(trough.transform, new Color(1f, 0.85f, 0.4f, 0.9f));
        healthFill = BarFill(trough.transform, new Color(0.82f, 0.08f, 0.1f));
        var frame = UIKit.Img(healthFrame, "bar_frame", Color.white, "Frame"); frame.rectTransform.Fill();
        var heart = UIKit.Icon(healthFrame, "heart", 52);
        heart.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(4, 0), new Vector2(52, 52));
        healthText = UIKit.Text(healthFrame, "100", 24, Color.white);
        healthText.rectTransform.Fill();

        var stam = UIKit.Rect("Stamina", group).Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(146, -98), new Vector2(340, 34));
        var st = UIKit.Img(stam, "bar_bg", Color.white, "Trough"); st.rectTransform.Fill(); st.rectTransform.offsetMin = new Vector2(20, 9); st.rectTransform.offsetMax = new Vector2(-20, -9);
        staminaFill = BarFill(st.transform, new Color(0.9f, 0.75f, 0.25f));
        var sf = UIKit.Img(stam, "bar_frame", Color.white, "Frame"); sf.rectTransform.Fill();
        var bolt = UIKit.Icon(stam, "stamina", 34);
        bolt.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(2, 0), new Vector2(34, 34));
    }

    static Image BarFill(Transform parent, Color color)
    {
        var f = UIKit.Img(parent, "bar_fill", color, "Fill");
        f.type = Image.Type.Filled;
        f.fillMethod = Image.FillMethod.Horizontal;
        f.rectTransform.Fill(2);
        return f;
    }

    void BuildObjective()
    {
        var plaque = objectiveFrame = UIKit.Img(combatRoot, "panel_iron", new Color(1, 1, 1, 0.95f), "Objective");
        objectivePlaque = plaque.rectTransform;
        plaque.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(40, -20), new Vector2(560, 74));
        objectiveIcon = UIKit.Icon(plaque.transform, "swords", 50);
        objectiveIcon.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(22, 0), new Vector2(50, 50));
        objectiveText = UIKit.Text(plaque.transform, "", 32, UIKit.Parchment);
        objectiveText.rectTransform.Fill(); objectiveText.rectTransform.offsetMin = new Vector2(80, 6); objectiveText.rectTransform.offsetMax = new Vector2(-24, -6);
        lastStandStatus = UIKit.Text(plaque.transform, "", 21, UIKit.Parchment, TextAlignmentOptions.Center, true);
        lastStandStatus.rectTransform.Place(new Vector2(.5f, 0f), new Vector2(.5f, 1f), new Vector2(0f, 1f), new Vector2(720, 28));
        lastStandStatus.gameObject.SetActive(false);
        hordeTierLabel = UIKit.Text(plaque.transform, "", 20, UIKit.Parchment, TextAlignmentOptions.Center, true);
        hordeTierLabel.rectTransform.Place(new Vector2(.5f, 0f), new Vector2(.5f, 1f), new Vector2(0f, -1f), new Vector2(510, 30));
        hordeTierLabel.outlineWidth = .16f;
        hordeTierLabel.gameObject.SetActive(false);
        gateRow = UIKit.Img(plaque.transform, "bar_bg", Color.white, "Gate Integrity").rectTransform;
        gateRow.Place(new Vector2(.5f, 0), new Vector2(.5f, 1), Vector2.zero, new Vector2(500, 36));
        gateFill = BarFill(gateRow, Color.green);
        gateLabel = UIKit.Text(gateRow, "", 22, Color.white, TextAlignmentOptions.Center, true);
        gateLabel.rectTransform.Fill();
        gateRow.gameObject.SetActive(false);

        var eventPanel=UIKit.Img(combatRoot,"panel_iron",new Color(.8f,.8f,.8f,.94f),"Horde Event");eventRoot=eventPanel.rectTransform;
        eventRoot.Place(new Vector2(.5f,1),new Vector2(.5f,1),new Vector2(40,-216),new Vector2(640,88));
        eventTitle=UIKit.Text(eventRoot,"",24,UIKit.Gold,TextAlignmentOptions.Center,true);
        eventTitle.rectTransform.Place(new Vector2(.5f,1),new Vector2(.5f,1),new Vector2(0,-8),new Vector2(600,32));
        eventDetail=UIKit.Text(eventRoot,"",21,UIKit.Parchment,TextAlignmentOptions.Center);
        eventDetail.rectTransform.Place(new Vector2(.5f,0),new Vector2(.5f,0),new Vector2(0,9),new Vector2(604,36));
        eventRoot.gameObject.SetActive(false);
        eventMarker=UIKit.Rect("Horde objective beacon",combatRoot);
        eventMarker.sizeDelta=new Vector2(260,75);
        eventTarget=UIKit.Text(eventMarker,"",24,UIKit.Gold,TextAlignmentOptions.Center,true);eventTarget.rectTransform.Fill();
        eventMarker.gameObject.SetActive(false);

        var scoreRow = UIKit.Rect("Score", combatRoot).Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-34, -26), new Vector2(420, 120));
        var crown = UIKit.Icon(scoreRow, "crown", 46);
        crown.rectTransform.Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(0, 0), new Vector2(46, 46));
        scoreText = UIKit.Text(scoreRow, "0", 42, UIKit.Gold, TextAlignmentOptions.TopRight, true);
        scoreText.rectTransform.Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-56, 4), new Vector2(360, 52));
        comboText = UIKit.Text(scoreRow, "", 30, new Color(1f, 0.55f, 0.25f), TextAlignmentOptions.TopRight);
        comboText.rectTransform.Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(0, -52), new Vector2(400, 40));
        comboBar = UIKit.Img(scoreRow, "bar_fill", new Color(1f, 0.55f, 0.25f), "Combo Timer");
        comboBar.type = Image.Type.Filled; comboBar.fillMethod = Image.FillMethod.Horizontal; comboBar.fillOrigin = 1;
        comboBar.rectTransform.Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(0, -94), new Vector2(220, 8));
    }

    void BuildBossBar()
    {
        bossRoot = UIKit.Rect("Boss", combatRoot).Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -112), new Vector2(820, 90));
        bossName = UIKit.Text(bossRoot, "The Warlord", 30, new Color(1f, 0.45f, 0.35f), TextAlignmentOptions.Bottom, true);
        bossName.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(800, 38));
        var bar = UIKit.Rect("Bar", bossRoot).Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), Vector2.zero, new Vector2(820, 52));
        var trough = UIKit.Img(bar, "bar_bg", Color.white, "Trough"); trough.rectTransform.Fill(); trough.rectTransform.offsetMin = new Vector2(30, 13); trough.rectTransform.offsetMax = new Vector2(-30, -13);
        bossFill = BarFill(trough.transform, new Color(0.55f, 0.05f, 0.35f));
        UIKit.Img(bar, "bar_frame", Color.white, "Frame").rectTransform.Fill();
        bossRoot.gameObject.SetActive(false);
    }

    void BuildWeapons()
    {
        var group = UIKit.Rect("Weapons", combatRoot).Place(new Vector2(1, 0), new Vector2(1, 0), new Vector2(-34, 30), new Vector2(320, 170));
        swordSlot = Slot(group, "sword", "1", new Vector2(-170, 34));
        bowSlot = Slot(group, "bow", "2", new Vector2(-40, 34));
        var arrowIcon = UIKit.Icon(group, "arrow", 40);
        arrowIcon.rectTransform.Place(new Vector2(1, 0), new Vector2(1, 0), new Vector2(-150, 0), new Vector2(40, 40));
        arrowText = UIKit.Text(group, "20", 30, UIKit.Parchment, TextAlignmentOptions.MidlineLeft);
        arrowText.rectTransform.Place(new Vector2(1, 0), new Vector2(1, 0), new Vector2(-10, -2), new Vector2(140, 44));
    }

    Image Slot(RectTransform parent, string icon, string key, Vector2 pos)
    {
        var s = UIKit.Img(parent, "slot", Color.white, "Slot " + icon);
        s.rectTransform.Place(new Vector2(1, 0), new Vector2(1, 0), pos, new Vector2(112, 112));
        var i = UIKit.Icon(s.transform, icon, 80);
        i.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(80, 80));
        var k = UIKit.Text(s.transform, key, 24, UIKit.Gold, TextAlignmentOptions.TopLeft, true);
        k.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(12, -6), new Vector2(40, 32));
        return s;
    }

    void BuildCrosshair()
    {
        crosshair = UIKit.Img(combatRoot, "crosshair", Color.white, "Crosshair");
        crosshair.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(56, 56));
        hitmarker = UIKit.Img(combatRoot, "hitmarker", Color.white, "Hitmarker");
        hitmarker.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(48, 48));
        hitmarker.enabled = false;
    }

    void BuildFeedback()
    {
        bannerRoot = UIKit.Rect("Banner", root).Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 150), new Vector2(1100, 210));
        var ribbon = UIKit.Img(bannerRoot, "banner", Color.white, "Ribbon");
        ribbon.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(1100, 160));
        bannerTitle = UIKit.Text(ribbon.transform, "", 60, UIKit.Gold, TextAlignmentOptions.Center, true);
        bannerTitle.rectTransform.Fill(); bannerTitle.rectTransform.offsetMin = new Vector2(150, 28); bannerTitle.rectTransform.offsetMax = new Vector2(-150, -8);
        bannerTitle.enableAutoSizing = true; bannerTitle.fontSizeMax = 60; bannerTitle.fontSizeMin = 30;
        bannerSub = UIKit.Text(bannerRoot, "", 32, UIKit.Parchment);
        bannerSub.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), Vector2.zero, new Vector2(1000, 50));
        bannerSub.enableAutoSizing = true;
        bannerSub.fontSizeMin = 22;
        bannerSub.fontSizeMax = 32;
        bannerRoot.gameObject.SetActive(false);

        var matte = UIKit.Rect("Breach cinema matte", root).Fill();
        breachMatte = matte.gameObject.AddComponent<CanvasGroup>();
        breachMatte.alpha = 0f;
        breachMatte.blocksRaycasts = false;
        breachMatte.interactable = false;
        foreach (int edge in new[] { 0, 1 })
        {
            var bar = UIKit.Img(matte, null, Color.black, edge == 0 ? "Lower band" : "Upper band");
            bar.raycastTarget = false;
            bar.rectTransform.anchorMin = new Vector2(0f, edge);
            bar.rectTransform.anchorMax = new Vector2(1f, edge);
            bar.rectTransform.pivot = new Vector2(.5f, edge);
            bar.rectTransform.anchoredPosition = Vector2.zero;
            bar.rectTransform.sizeDelta = new Vector2(0f, 58f);
        }

        var toasts = UIKit.VList(combatRoot, 6, null, TextAnchor.LowerCenter);
        toastRoot = (RectTransform)toasts.transform;
        toastRoot.Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 115), new Vector2(900, 300));
        toasts.childForceExpandWidth = false;
        toasts.childControlWidth = true;

        var feed = UIKit.VList(combatRoot, 4, null, TextAnchor.LowerLeft);
        feedRoot = (RectTransform)feed.transform;
        feedRoot.Place(new Vector2(0, 0), new Vector2(0, 0), new Vector2(34, 30), new Vector2(520, 260));

        var hints = UIKit.Img(combatRoot, "panel_dark", Color.white, "Hint panel");
        var hintRect = hints.rectTransform;
        hintRect.anchorMin = new Vector2(.25f, 0);
        hintRect.anchorMax = new Vector2(.75f, 0);
        hintRect.offsetMin = new Vector2(0, 16);
        hintRect.offsetMax = new Vector2(0, 94);
        hintPanel = hints.gameObject.AddComponent<CanvasGroup>();
        hintPanel.alpha = 0;
        hintText = UIKit.Text(hints.transform, "", 25, UIKit.Parchment);
        hintText.name = "Controls and interactions";
        hintText.rectTransform.Fill(12);
        hintText.enableAutoSizing = true;
        hintText.fontSizeMin = 19;
        hintText.fontSizeMax = 25;

        fpsText = UIKit.Text(root, "", 20, Color.white, TextAlignmentOptions.TopLeft);
        fpsText.rectTransform.Place(new Vector2(0, 0), new Vector2(0, 0), new Vector2(8, 300), new Vector2(200, 30));
    }

    // ------------------------------------------------------------ menus

    void BuildMenus()
    {
        shade = UIKit.Img(root, null, UIKit.Shade, "Shade").rectTransform;
        shade.GetComponent<Image>().raycastTarget = true;
        shade.Fill();
        shade.gameObject.SetActive(false);

        pausePage = SharedPanels.Page(root, "Pause", new Vector2(620, 760), "Paused");
        var list = UIKit.VList(pausePage.transform, 16, null, TextAnchor.UpperCenter);
        ((RectTransform)list.transform).Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -160), new Vector2(380, 560));
        list.childForceExpandWidth = false; list.childControlWidth = false;
        UIKit.Button(list.transform, "Resume", () => gm?.Resume());
        UIKit.Button(list.transform, "Settings", () => Swap(pausePage, settingsPage));
        UIKit.Button(list.transform, "How to Play", () => Swap(pausePage, helpPage));
        UIKit.Button(list.transform, "Restart", () => gm?.RestartGame());
        UIKit.Button(list.transform, "Main Menu", () => gm?.QuitGame());

        settingsPage = SharedPanels.Settings(root, () => Swap(settingsPage, pausePage));
        helpPage = SharedPanels.HowToPlay(root, () => Swap(helpPage, pausePage));
    }

    static void Swap(UIPage from, UIPage to) { from.Hide(); to.Show(); }

    void OnPauseChanged(bool paused)
    {
        shade.gameObject.SetActive(paused);
        if (paused) pausePage.Show();
        else { pausePage.Hide(); settingsPage.Hide(); helpPage.Hide(); }
    }

    void OnMatchEnded(bool victory)
    {
        shade.gameObject.SetActive(true);
        bannerRoot.gameObject.SetActive(false);
        string title = victory
            ? (gm.Mode == GameMode.LastStand ? LastStandDirector.VictoryLine : "Victory")
            : (gm.Mode == GameMode.EndlessHorde ? "Your Legend Ends" : "Defeat");
        endPage = SharedPanels.Page(root, "End", new Vector2(1000, 860), title);
        endPage.transform.SetAsLastSibling();

        var sub = UIKit.Text(endPage.transform, GameSettings.ModeName(gm.Mode) + "  ·  " + GameSettings.Difficulty, 28, UIKit.Parchment);
        sub.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -140), new Vector2(900, 40));
        if (gm.Gate != null)
        {
            bool outerHeld = gm.Outer != null && !gm.Outer.Breached;
            if (victory)
            {
                string defense = outerHeld ? $"Outer wall held at {gm.Outer.Integrity:P0}" : $"Keep held at {gm.Gate.Integrity:P0}";
                sub.text = $"{defense}   +{gm.GateBonus:N0} defense bonus";
            }
            else sub.text = gm.Gate.Health <= 0 ? "The sanctuary gate was breached" :
                outerHeld ? "The knight fell defending the outer wall" : "The knight fell defending the Keep";
        }
        var score = UIKit.Text(endPage.transform, gm.Score.ToString("N0"), 76, UIKit.Gold, TextAlignmentOptions.Center, true);
        score.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -188), new Vector2(900, 90));
        var best = UIKit.Text(endPage.transform, gm.NewRecord ? "New record!" : "Best: " + GameSettings.HighScore(gm.Mode).ToString("N0"), 28, gm.NewRecord ? new Color(1f, 0.6f, 0.3f) : UIKit.GoldDim);
        best.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -280), new Vector2(900, 40));

        var stats = UIKit.Rect("Stats", endPage.transform).Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -340), new Vector2(820, 330));
        var grid = stats.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(400, 44); grid.spacing = new Vector2(20, 4);
        int total = gm.currentKills;
        float acc = gm.ArrowsFired > 0 ? gm.ArrowsHit / (float)gm.ArrowsFired : 0f;
        var lines = new List<(string, string)>
        {
            ("Undead slain", total.ToString()),
            ("Time", $"{Mathf.FloorToInt(gm.MatchTime / 60f)}:{Mathf.FloorToInt(gm.MatchTime % 60f):00}"),
            ("Best combo", "x" + gm.BestCombo),
            ("Arrow accuracy", gm.ArrowsFired > 0 ? Mathf.RoundToInt(acc * 100) + "%" : "-"),
            ("Headshots", gm.Headshots.ToString()),
            ("Damage taken", Mathf.RoundToInt(gm.DamageTaken).ToString()),
        };
        if (gm.Mode == GameMode.EndlessHorde) lines.Insert(1, ("Wave reached", gm.Wave.ToString()));
        foreach (var kv in gm.killsByType)
            if (kv.Value > 0) lines.Add((ZombieTypes.Get(kv.Key).name + "s", kv.Value.ToString()));
        foreach (var (k, v) in lines)
        {
            var cell = UIKit.Rect("Cell", stats);
            var a = UIKit.Text(cell, k, 26, UIKit.Parchment, TextAlignmentOptions.MidlineLeft); a.rectTransform.Fill();
            var b = UIKit.Text(cell, v, 26, UIKit.Gold, TextAlignmentOptions.MidlineRight); b.rectTransform.Fill();
        }

        var buttons = UIKit.HList(endPage.transform, 30);
        ((RectTransform)buttons.transform).Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 46), new Vector2(760, 72));
        buttons.childForceExpandWidth = false; buttons.childControlWidth = false;
        UIKit.Button(buttons.transform, "Play Again", () => gm.RestartGame(), 340);
        UIKit.Button(buttons.transform, "Main Menu", () => gm.QuitGame(), 340);
        endPage.Show();
    }

    // ------------------------------------------------------------ events

    void OnPlayerDamaged(float amount)
    {
        vignetteAlpha = Mathf.Min(0.75f, vignetteAlpha + 0.25f + amount / 60f);
        healthFrame.localScale = Vector3.one * 1.05f;
    }

    void OnKilled(EnemyController e, int points)
    {
        string name = e != null && e.Stats != null ? e.Stats.name : "Zombie";
        var row = UIKit.HList(feedRoot, 8, TextAnchor.MiddleLeft);
        row.Layout(36);
        row.childForceExpandHeight = false;
        UIKit.Icon(row.transform, "skull", 30).Layout(30, 30);
        var t = UIKit.Text(row.transform, $"{name} slain  <color=#F5CB73>+{points}</color>", 24, UIKit.Parchment, TextAlignmentOptions.MidlineLeft);
        t.Layout(36, 440);
        transients.Add(((RectTransform)row.transform, Time.unscaledTime, 4f));
        while (feedRoot.childCount > 6) DestroyImmediate(feedRoot.GetChild(0).gameObject);
        scoreText.transform.localScale = Vector3.one * 1.15f;
    }

    void OnEnemyDamaged(EnemyController e, float amount, Vector3 at)
    {
        if (!GameSettings.ShowDamageNumbers) return;
        var t = UIKit.Text(combatRoot, Mathf.Max(1, Mathf.RoundToInt(amount * 10)).ToString(), amount >= 2f ? 38 : 30, amount >= 2f ? new Color(1f, 0.6f, 0.2f) : Color.white, TextAlignmentOptions.Center, true);
        t.rectTransform.sizeDelta = new Vector2(160, 50);
        numbers.Add((t, at + new Vector3(Random.Range(-0.3f, 0.3f), 0.2f, Random.Range(-0.3f, 0.3f)), Time.unscaledTime));
        if (numbers.Count > 24) { Destroy(numbers[0].t.gameObject); numbers.RemoveAt(0); }
    }

    // ------------------------------------------------------------ per frame

    void Update()
    {
        if (cam == null) cam = Camera.main;
        float dt = Time.unscaledDeltaTime;
        bool breachShot = gm?.Outer?.Cinematic == true;
        if (breachMatte != null && (breachShot || breachMatte.alpha > 0))
            breachMatte.alpha = Mathf.MoveTowards(breachMatte.alpha, breachShot ? 1f : 0f, dt * 8f);
        if (gm != null && gm.LastStand != null)
        {
            bool cinematic = gm.LastStand.RevealingGrave || gm.State == GameManager.MatchState.Dawn || gm.State == GameManager.MatchState.Won;
            combatGroup.alpha = Mathf.MoveTowards(combatGroup.alpha, cinematic ? 0f : 1f, dt / .4f);
        }
        else if (gm != null && gm.Outer != null)
        {
            combatGroup.alpha = breachShot ? 0f : 1f;
        }
        else if (gm != null && gm.Mode == GameMode.EndlessHorde)
        {
            bool reveal = gm.HordeGrave != null && gm.HordeGrave.Revealing;
            combatGroup.alpha = Mathf.MoveTowards(combatGroup.alpha,
                reveal || gm.ChoosingBoon ? 0f : 1f, dt / .22f);
        }

        if (playerHealth != null)
        {
            float f = playerHealth.Fraction;
            healthFill.fillAmount = Mathf.Lerp(healthFill.fillAmount, f, 1f - Mathf.Exp(-14f * dt));
            ghost = ghost > f ? Mathf.MoveTowards(ghost, f, dt * 0.35f) : f;
            healthGhost.fillAmount = ghost;
            healthText.text = Mathf.CeilToInt(playerHealth.currentHealth) + " / " + Mathf.RoundToInt(playerHealth.maxHealth);
            // low health heartbeat
            float low = f < 0.3f && !playerHealth.IsDead ? (0.25f + Mathf.Sin(Time.unscaledTime * 6f) * 0.12f) * (1f - f / 0.3f) : 0f;
            vignetteAlpha = Mathf.Max(low, vignetteAlpha - dt * 0.9f);
            var stand = gm != null ? gm.LastStand : null;
            bool inCorruption = stand != null && gm.State == GameManager.MatchState.Playing && stand.Clearance < 0f;
            vignette.color = inCorruption
                ? new Color(.28f, .025f, .22f, Mathf.Max(vignetteAlpha, .5f))
                : new Color(.7f, 0f, 0f, vignetteAlpha);
            healthFrame.localScale = Vector3.Lerp(healthFrame.localScale, Vector3.one, 1f - Mathf.Exp(-10f * dt));
        }

        if (player != null)
        {
            staminaFill.fillAmount = player.Stamina / player.maxStamina;
            staminaFill.color = player.Exhausted ? new Color(0.6f, 0.35f, 0.2f) : new Color(0.9f, 0.75f, 0.25f);
            bool bow = player.CurrentWeapon == Weapon.Bow;
            swordSlot.sprite = UIKit.Sprite(bow ? "slot" : "slot_active");
            bowSlot.sprite = UIKit.Sprite(bow ? "slot_active" : "slot");
            swordSlot.rectTransform.localScale = Vector3.Lerp(swordSlot.rectTransform.localScale, Vector3.one * (bow ? 0.86f : 1f), 1f - Mathf.Exp(-12f * dt));
            bowSlot.rectTransform.localScale = Vector3.Lerp(bowSlot.rectTransform.localScale, Vector3.one * (bow ? 1f : 0.86f), 1f - Mathf.Exp(-12f * dt));
            arrowText.text = player.Arrows + " / " + player.maxArrows;
            arrowText.color = player.Arrows == 0 ? new Color(1f, 0.4f, 0.3f) : UIKit.Parchment;
            crosshair.enabled = bow && !(gm != null && (gm.IsPaused || gm.State == GameManager.MatchState.Won ||
                gm.State == GameManager.MatchState.Lost || gm.State == GameManager.MatchState.Dawn));
            float spread = bow ? Mathf.Lerp(1.5f, 0.75f, player.DrawAmount) * (player.IsAiming ? 0.85f : 1f) : 1f;
            crosshair.rectTransform.localScale = Vector3.one * spread;
            crosshair.color = player.DrawAmount >= 0.99f ? new Color(1f, 0.85f, 0.4f) : Color.white;
        }

        hitmarkerTimer -= dt;
        hitmarker.enabled = hitmarkerTimer > 0f;

        if (gm != null)
        {
            objectiveText.text = gm.Objective;
            if (gm.Mode == GameMode.EndlessHorde)
            {
                var tier = HordeDirector.Pressure(gm.Wave);
                hordeTierLabel.gameObject.SetActive(gm.Wave > 0);
                hordeTierLabel.text = tier.Name;
                hordeTierLabel.color = tier.Accent;
                objectiveFrame.color = Color.Lerp(Color.white, tier.Accent, .58f);
                bossRoot.anchoredPosition = new Vector2(40f, -136f);
            }
            var gate = gm.Gate;
            gateRow.gameObject.SetActive(gate != null);
            if (gate != null)
            {
                var outer = gm.Outer;
                bool defendingWall = outer != null && !outer.Breached;
                float hp = defendingWall ? outer.Integrity : gate.Integrity;
                Color condition = hp > .5f ? Color.Lerp(UIKit.Gold, new Color(.16f,.51f,.27f), hp * 2 - 1)
                    : Color.Lerp(new Color(.78f,.09f,.06f), UIKit.Gold, hp * 2);
                gateFill.fillAmount = hp;
                gateFill.color = Color.Lerp(condition, Color.white, Mathf.Clamp01(1 - (Time.time - gate.LastImpact) * 3));
                gateLabel.text = $"{(defendingWall ? "OUTER GATE" : "KEEP GATE")}   {Mathf.CeilToInt(hp * 100)}%";
                AlignSiegeObjective();
            }
            scoreText.text = gm.Score.ToString("N0");
            scoreText.transform.localScale = Vector3.Lerp(scoreText.transform.localScale, Vector3.one, 1f - Mathf.Exp(-8f * dt));
            comboText.text = gm.Combo >= 2 ? $"{gm.Combo} kill streak  x{gm.ComboMultiplier}" : "";
            comboBar.fillAmount = gm.Combo >= 2 ? gm.ComboTimeLeft / Boons.ComboWindow : 0f;
            var boss = gm.Boss;
            var revenant = gm.HordeGraveActive ? gm.HordeGrave.Duelist : null;
            if (revenant != null) boss = revenant.GetComponent<EnemyController>();
            else if (gm.Mode == GameMode.EndlessHorde && (boss == null || boss.IsDead))
            {
                foreach (var contender in EnemyController.All)
                {
                    if (contender == null || contender.IsDead || !contender.isBoss) continue;
                    boss = contender;
                    break;
                }
            }
            bool showBoss = boss != null && !boss.IsDead;
            bossRoot.gameObject.SetActive(showBoss);
            if (showBoss)
            {
                bossName.text = revenant != null ? "Your Revenant" :
                    boss.Stats.name == "Warlord" ? "The Warlord" : boss.Stats.name + " Champion";
                bossFill.fillAmount = Mathf.Lerp(bossFill.fillAmount, boss.HealthFraction, 1f - Mathf.Exp(-8f * dt));
            }
        }

        UpdateModeObjective();
        if(boonRoot!=null&&boonChoices!=null)
        {
            int choice=GameInput.BoonChoiceDown;
            if(choice>=0)DebugPickBoon(choice);
        }
        if (gm == null || gm.LastStand == null || (!gm.ChoosingBoon && !gm.IsPaused)) UpdateBanner(dt);
        UpdateTransients();
        UpdateNumbers();
        UpdateEnemyBars();
        UpdateThreats();

        UpdateHint(dt);

        fpsText.gameObject.SetActive(GameSettings.ShowFps);
        if (GameSettings.ShowFps)
        {
            fpsFrames++; fpsTimer += dt;
            if (fpsTimer > 0.5f) { fpsText.text = Mathf.RoundToInt(fpsFrames / fpsTimer) + " fps"; fpsFrames = 0; fpsTimer = 0; }
        }
    }

    void UpdateHint(float dt)
    {
        hintPanel.alpha = 0f;
        if (gm == null || gm.IsPaused || gm.ChoosingBoon || gm.Outer?.Cinematic == true ||
            gm.LastStand?.RevealingGrave == true || gm.HordeGrave?.Revealing == true ||
            gm.State != GameManager.MatchState.Playing)
            return;

        hintTimer -= dt;
        string prompt = gm.Outer?.InteractionPrompt;
        var horde = gm.Horde;
        if (horde != null)
        {
            if (horde.GobletActive)
                prompt = "Goblet active\nDouble spawn rate, movement speed and kill score";
            else if (horde.Goblet != null && player != null && horde.Goblet.InReach(player.transform.position))
            {
                string key = GameInput.UsingGamepad ? "X / Square" : "F";
                prompt = horde.CanClaimGoblet ? $"<b>{key}  Drink from the goblet</b>\nDouble spawns, speed and kill score this wave"
                    : "The goblet reopens next wave";
            }
        }
        if (!string.IsNullOrEmpty(prompt))
        {
            hintText.text = prompt;
            hintPanel.alpha = 1f;
        }
        else if (hintTimer > 0f)
        {
            hintText.text = GameInput.ControlsHint;
            hintPanel.alpha = Mathf.Clamp01(hintTimer / 2f);
        }
    }

    void UpdateModeObjective()
    {
        var stand = gm != null ? gm.LastStand : null;
        bool showStand = stand != null && gm.State == GameManager.MatchState.Playing && !gm.IsPaused && !gm.ChoosingBoon;
        lastStandStatus.gameObject.SetActive(showStand);
        if (showStand)
        {
            float clearance = stand.Clearance;
            lastStandStatus.color = clearance <= 8f ? new Color(1f, .47f, .35f) : UIKit.Gold;
            lastStandStatus.text = clearance < 0f ? "CORRUPTION  •  RETURN TO THE COURTYARD" :
                $"{stand.PhaseName}  •  {Mathf.CeilToInt(clearance)} m TO CORRUPTION";
            eventRoot.gameObject.SetActive(false);
            eventMarker.gameObject.SetActive(false);
            if (clearance <= 8f) ShowObjectiveMarker(stand.Center + Vector3.up * 1.5f, "COURTYARD", UIKit.Gold);
            return;
        }

        var director=gm!=null?gm.Horde:null;
        bool visible=director!=null&&director.Current!=HordeEvent.None&&gm.State==GameManager.MatchState.Playing&&!gm.ChoosingBoon;
        eventRoot.gameObject.SetActive(visible);eventMarker.gameObject.SetActive(false);
        if (gm != null && gm.Gate != null && gm.State == GameManager.MatchState.Playing && !gm.IsPaused && !gm.ChoosingBoon)
        {
            if (gm.Outer != null && gm.Outer.Cinematic) return;
            if (gm.Outer != null && !gm.Outer.Breached)
            {
                Vector3 wall = gm.Outer.Structure.World(0f, 6.8f, 0f);
                if (player != null && (player.transform.position - wall).sqrMagnitude > 12 * 12)
                    ShowObjectiveMarker(wall, "OUTER GATE", UIKit.Gold);
            }
            else if (player != null && (player.transform.position - gm.Gate.Approach).sqrMagnitude > 9 * 9)
                ShowObjectiveMarker(gm.Gate.transform.position + Vector3.up * 3, "KEEP GATE", UIKit.Gold);
            return;
        }
        if (!visible)
        {
            if (director != null && director.Goblet != null && gm.ReinforcementsPending &&
                gm.State == GameManager.MatchState.Playing && !gm.IsPaused && !gm.ChoosingBoon && !director.CanClaimGoblet)
                ShowObjectiveMarker(director.Goblet.Target, "VERDANT GOBLET", HordeGoblet.Tint);
            return;
        }
        eventTitle.text=director.Title;eventTitle.color=director.EventColor;eventDetail.text=director.Objective;
        Vector3 target;string label;
        if(director.Totem!=null&&!director.Totem.IsBroken){target=director.Totem.Target+Vector3.up*1.9f;label="DESTROY THE TOTEM";}
        else if(director.Current==HordeEvent.ToxicFog&&director.HasRefuge){target=director.Refuge+Vector3.up*1.5f;label="HIGH BRIDGE";}
        else return;
        ShowObjectiveMarker(target, label, director.EventColor);
    }

    void AlignSiegeObjective()
    {
        // The health frame ends 642 reference pixels from the left. Stack
        // the objective below it when the centred plaque would intersect it.
        float leftEdge = (combatRoot.rect.width - objectivePlaque.rect.width) * .5f;
        float top = leftEdge < 654f ? -166f : -20f;
        objectivePlaque.anchoredPosition = new Vector2(0f, top);
        bossRoot.anchoredPosition = new Vector2(0f, top - objectivePlaque.rect.height - gateRow.rect.height - 12f);
    }

    void ShowObjectiveMarker(Vector3 target, string label, Color color)
    {
        if(cam==null||player==null)return;
        var viewport=cam.WorldToViewportPoint(target);
        if(viewport.z<0){viewport.x=1-viewport.x;viewport.y=1-viewport.y;}
        Vector2 point=new Vector2((viewport.x-.5f)*root.rect.width,(viewport.y-.5f)*root.rect.height);
        point.x=Mathf.Clamp(point.x,-root.rect.width*.5f+150,root.rect.width*.5f-150);
        float upperMargin = gm != null && gm.Mode == GameMode.EndlessHorde && bossRoot.gameObject.activeSelf ? 290f : 225f;
        point.y=Mathf.Clamp(point.y,-root.rect.height*.5f+130,root.rect.height*.5f-upperMargin);
        eventMarker.anchorMin=eventMarker.anchorMax=eventMarker.pivot=new Vector2(.5f,.5f);eventMarker.anchoredPosition=point;
        eventTarget.text=$"{label}\n{Mathf.RoundToInt(Vector3.Distance(player.transform.position,target))} m";
        eventTarget.color=color;eventMarker.gameObject.SetActive(true);
    }

    void UpdateBanner(float dt)
    {
        if (!bannerRoot.gameObject.activeSelf) return;
        bannerTimer -= dt;
        float age = bannerDuration - bannerTimer;
        float a = Mathf.Clamp01(age / 0.25f) * Mathf.Clamp01(bannerTimer / 0.4f);
        float s = Mathf.Lerp(1.25f, 1f, Mathf.Clamp01(age / 0.25f));
        bannerRoot.localScale = Vector3.one * s;
        foreach (var g in bannerRoot.GetComponentsInChildren<Graphic>()) { var c = g.color; c.a = a; g.color = c; }
        if (bannerTimer <= 0f) bannerRoot.gameObject.SetActive(false);
    }

    void UpdateTransients()
    {
        for (int i = transients.Count - 1; i >= 0; i--)
        {
            var (rt, born, life) = transients[i];
            if (rt == null) { transients.RemoveAt(i); continue; }
            float age = Time.unscaledTime - born;
            float a = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((life - age) / 0.4f);
            foreach (var g in rt.GetComponentsInChildren<Graphic>()) { var c = g.color; c.a = a; g.color = c; }
            if (age > life) { Destroy(rt.gameObject); transients.RemoveAt(i); }
        }
    }

    void UpdateNumbers()
    {
        for (int i = numbers.Count - 1; i >= 0; i--)
        {
            var (t, world, born) = numbers[i];
            float age = Time.unscaledTime - born;
            if (t == null || age > 0.9f || cam == null) { if (t != null) Destroy(t.gameObject); numbers.RemoveAt(i); continue; }
            Vector3 sp = cam.WorldToScreenPoint(world + Vector3.up * age * 1.2f);
            t.gameObject.SetActive(sp.z > 0);
            if (sp.z > 0) t.rectTransform.position = sp;
            t.alpha = Mathf.Clamp01((0.9f - age) / 0.3f);
            t.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.4f, 1f, Mathf.Clamp01(age * 6f));
        }
    }

    // floating health bars above recently hurt zombies
    void UpdateEnemyBars()
    {
        int used = 0;
        if (cam != null)
        {
            foreach (var e in EnemyController.All)
            {
                if (e == null || e.IsDead || e == gm?.Boss || Time.time - e.LastHitTime > 3f) continue;
                Vector3 sp = cam.WorldToScreenPoint(e.HeadPosition + Vector3.up * 0.3f);
                if (sp.z <= 0 || sp.z > 40f) continue;
                if (used >= barPool.Count)
                {
                    var r = UIKit.Rect("Enemy Bar", combatRoot);
                    r.sizeDelta = new Vector2(90, 12);
                    var bg = UIKit.Img(r, "bar_bg", new Color(1, 1, 1, 0.9f), "Bg"); bg.rectTransform.Fill();
                    var fill = BarFill(r, new Color(0.85f, 0.15f, 0.12f));
                    r.SetSiblingIndex(1);
                    barPool.Add((r, fill));
                }
                var (rt, f) = barPool[used++];
                rt.gameObject.SetActive(true);
                rt.position = sp;
                rt.localScale = Vector3.one * Mathf.Clamp(12f / sp.z, 0.6f, 1.4f);
                f.fillAmount = e.HealthFraction;
            }
        }
        for (int i = used; i < barPool.Count; i++) barPool[i].root.gameObject.SetActive(false);
    }

    // red chevrons at the screen edge for close zombies you can't see
    void UpdateThreats()
    {
        int used = 0;
        if (cam != null && player != null)
        {
            foreach (var e in EnemyController.All)
            {
                if (e == null || e.IsDead) continue;
                Vector3 to = e.transform.position - player.transform.position;
                if (to.magnitude > 11f) continue;
                Vector3 vp = cam.WorldToViewportPoint(e.transform.position + Vector3.up);
                if (vp.z > 0 && vp.x > 0.05f && vp.x < 0.95f && vp.y > 0.05f && vp.y < 0.95f) continue;
                if (used >= 6) break;
                if (used >= threatPool.Count)
                {
                    var img = UIKit.Icon(combatRoot, "threat", 54);
                    threatPool.Add(img);
                }
                var t = threatPool[used++];
                t.gameObject.SetActive(true);
                Vector3 local = cam.transform.InverseTransformDirection(to);
                float ang = Mathf.Atan2(local.x, local.z);
                Vector2 dir = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang));
                t.rectTransform.anchoredPosition = Vector2.zero;
                t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                t.rectTransform.anchoredPosition = dir * 300f;
                t.rectTransform.localRotation = Quaternion.Euler(0, 0, -ang * Mathf.Rad2Deg);
                t.color = new Color(1f, 0.2f, 0.15f, Mathf.Lerp(1f, 0.35f, to.magnitude / 11f));
            }
        }
        for (int i = used; i < threatPool.Count; i++) threatPool[i].gameObject.SetActive(false);
    }
}
