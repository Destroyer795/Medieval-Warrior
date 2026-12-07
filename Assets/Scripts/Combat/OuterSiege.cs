using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// Owns the playable wall and the short ground route joining its door to the baked village.
public sealed class OuterSiege : MonoBehaviour
{
    internal const float FinalAssaultAt = 90f;
    internal const float OuterDuration = 125f;
    internal const float KeepDuration = 100f;
    internal const float BreachDuration = 1.72f;
    public ForegateStructure Structure { get; private set; }
    public float Health { get; private set; }
    public float MaxHealth { get; private set; }
    public float Integrity => MaxHealth > 0 ? Health / MaxHealth : 0;
    public bool Breached => Health <= 0;
    public bool Cinematic { get; private set; }
    public float HoldSeconds { get; private set; }
    public float KeepSeconds { get; private set; }
    public bool ReinforcementsStopped => HoldSeconds >= OuterDuration || KeepSeconds >= KeepDuration;
    internal bool FinalAssault => HoldSeconds >= FinalAssaultAt;
    internal float OuterProgress => Mathf.Clamp01(HoldSeconds / FinalAssaultAt);
    public int StonesRemaining { get; private set; }
    public bool StoneReady => StonesRemaining > 0 && Time.time >= stoneReadyAt;
    internal bool PassageClear => Breached && (!Cinematic || breachTime >= .82f);

    GameManager match;
    PlayerControlSpeed knight;
    CameraFollow cameraRig;
    Terrain terrain;
    Vector3 handoff, stoneHome;
    Quaternion stoneRotation, cradleRotation;
    readonly List<EnemyController> victims = new List<EnemyController>();
    readonly List<Vector3> keepEntries = new();
    readonly List<Vector3> exteriorEntries = new();
    readonly List<Vector3> villageMerges = new();
    readonly RaycastHit[] routeHits = new RaycastHit[16];
    int exteriorEntry, keepEntry;
    SiegeGateFace frontage;
    float stoneReadyAt, stoneFall = -1, breachTime, nextImpact;
    bool restoreControl;
    bool openingCuePlayed;

    public static OuterSiege Create(GameManager match, PlayerHealth health)
    {
        var outer = match.gameObject.AddComponent<OuterSiege>();
        outer.match = match;
        outer.knight = health.GetComponent<PlayerControlSpeed>();
        outer.cameraRig = Camera.main != null ? Camera.main.GetComponent<CameraFollow>() : null;
        outer.terrain = Terrain.activeTerrain;
        outer.Structure = ForegateStructure.Build();
        if (outer.Structure == null)
        {
            Destroy(outer);
            return null;
        }
        outer.Structure.transform.SetParent(match.transform, true);
        outer.frontage = new SiegeGateFace(outer.Structure.transform,
            outer.Structure.WestLeaf.GetComponentInChildren<BoxCollider>(),
            outer.Structure.EastLeaf.GetComponentInChildren<BoxCollider>());
        outer.MaxHealth = GameSettings.Difficulty switch
        {
            Difficulty.Squire => 580, Difficulty.Warlord => 480, _ => 540
        };
        outer.Health = outer.MaxHealth;
        outer.handoff = match.Gate.Approach;
        // Keep the march in the cleared avenue until the plaza in front of the sanctuary.
        for (int depth = 65; depth <= 74; depth++)
        {
            Vector3 probe = outer.Ground(outer.Structure.World(0, 0, depth));
            if (!match.Gate.TryReach(match.Gate.Approach, probe, 2f, out var entry) ||
                UnityEngine.AI.NavMesh.Raycast(entry, match.Gate.Approach, out _, UnityEngine.AI.NavMesh.AllAreas)) continue;
            outer.handoff = entry;
            break;
        }
        outer.FindKeepEntries();
        outer.FindExteriorEntries();
        outer.FindVillageMerges();
        outer.StonesRemaining = 1 + outer.Structure.ReserveStones;
        outer.stoneHome = outer.Structure.ReadyStone.localPosition;
        outer.stoneRotation = outer.Structure.ReadyStone.localRotation;
        outer.cradleRotation = outer.Structure.Cradle.localRotation;
        Vector3 start = outer.Structure.World(9, 6.45f, -.10f);
        Vector3 heading = Vector3.ProjectOnPlane(outer.Structure.World(0, 0, -12) - start, Vector3.up);
        Quaternion facing = Quaternion.LookRotation(heading);
        health.transform.SetPositionAndRotation(start, facing);
        if (health.TryGetComponent<Rigidbody>(out var body))
        {
            body.position = start;
            body.rotation = facing;
            if (!body.isKinematic) body.linearVelocity = Vector3.zero;
        }
        outer.knight.Equip(Weapon.Bow);
        outer.cameraRig?.FaceGraveFromKnight(start + heading);
        Physics.SyncTransforms();
        return outer;
    }

    internal float GroundHeight(Vector3 at) => terrain != null
        ? terrain.SampleHeight(at) + terrain.transform.position.y + .055f : Structure.World(0, 0, 0).y;

    Vector3 Ground(Vector3 at)
    {
        at.y = GroundHeight(at);
        return at;
    }

    internal EnemyController Deploy(ZombieSpawner spawner, ZombieType type, bool boss)
    {
        if (ReinforcementsStopped) return null;

        // Keep the breached doorway active while more graves open around the Keep.
        if (Breached && keepEntries.Count > 0 && Random.value < .72f)
        {
            for (int i = 0; i < keepEntries.Count; i++)
            {
                Vector3 entry = keepEntries[keepEntry++ % keepEntries.Count];
                Vector2 scatter = Random.insideUnitCircle * 2.5f;
                if (match.Gate.TryReach(entry, entry + new Vector3(scatter.x, 0, scatter.y), 1.1f, out var varied) &&
                    !NavMesh.Raycast(entry, varied, out _, NavMesh.AllAreas))
                    entry = varied;
                if (Vector3.ProjectOnPlane(entry - knight.transform.position, Vector3.up).sqrMagnitude < 9f * 9f) continue;
                var reinforcement = spawner.SpawnAt(type, boss, entry, match.Gate.Approach);
                if (reinforcement != null) return reinforcement;
            }
        }

        float scale = ZombieTypes.Get(type).scale * (boss && type != ZombieType.Warlord ? 1.15f : 1f);
        for (int attempt = 0; attempt < 12; attempt++)
        {
            Vector3 field = exteriorEntries[exteriorEntry++ % exteriorEntries.Count];
            Vector2 scatter = Random.insideUnitCircle * 2.5f;
            Vector3 start = ApproachPoint(field.x + scatter.x, field.z + scatter.y);
            Vector3 shoulder = ApproachPoint(Mathf.Clamp(field.x * .37f, -5f, 5f), -12f);
            if (!ClearExteriorRoute(start, shoulder)) start = ApproachPoint(field.x, field.z);
            if (!RevenantCrowd.HasRoom(start, .32f * scale, 1.8f * scale)) continue;
            // Configure the detached ground route before starting the rise.
            var enemy = spawner.SpawnAt(type, boss, handoff, match.Gate.Approach, false, exterior: true);
            if (enemy == null) return null;
            enemy.SetOuterOrder(this, start, emerge: true);
            return enemy;
        }
        return null;
    }

    void FindKeepEntries()
    {
        // Sample both flanks and the rear lanes of the keep as well as the plaza.
        Vector3 from = match.Gate.Approach;
        for (int i = 0; i < 12; i++)
        {
            Vector3 direction = Quaternion.AngleAxis(i * 137.5f, Vector3.up) * match.Gate.Outward;
            for (int distance = 15; distance <= 33; distance += 6)
            {
                if (!match.Gate.TryReach(from, Ground(from + direction * distance), 4f, out var at) ||
                    Depth(at) < 14f || (at - from).sqrMagnitude < 11f * 11f ||
                    !NavMesh.FindClosestEdge(at, out var edge, NavMesh.AllAreas) || edge.distance < .65f ||
                    keepEntries.Exists(existing => (existing - at).sqrMagnitude < 7f * 7f)) continue;
                keepEntries.Add(at);
                break;
            }
        }
        keepEntry = Random.Range(0, keepEntries.Count);
    }

    void FindExteriorEntries()
    {
        foreach (float side in new[] { -28f, 15f, 0f, 28f, -15f })
        {
            float depth = Mathf.Abs(side) > 20f ? -18f : -34f;
            Vector3 shoulder = ApproachPoint(Mathf.Clamp(side * .37f, -5f, 5f), -12f);
            for (int i = 0; i < 4; i++)
            {
                float x = side * (1f - .12f * i);
                float z = depth - i * 2f;
                if (!ClearExteriorRoute(ApproachPoint(x, z), shoulder)) continue;
                exteriorEntries.Add(new Vector3(x, 0, z));
                break;
            }
        }
        if (exteriorEntries.Count == 0) exteriorEntries.Add(new Vector3(0, 0, -29f));
        exteriorEntry = Random.Range(0, exteriorEntries.Count);
    }

    bool ClearExteriorRoute(Vector3 start, Vector3 end)
    {
        Vector3 previous = start;
        int steps = Mathf.CeilToInt(Vector3.Distance(start, end) / 2f);
        for (int i = 1; i <= steps; i++)
        {
            Vector3 next = Ground(Vector3.Lerp(start, end, (float)i / steps));
            Vector3 step = next - previous;
            if (Mathf.Abs(step.y) > Vector3.ProjectOnPlane(step, Vector3.up).magnitude * .62f ||
                SweepGround(previous, step, .53f, 2.4f).sqrMagnitude < step.sqrMagnitude * .98f) return false;
            previous = next;
        }
        return true;
    }

    void FindVillageMerges()
    {
        foreach (float side in new[] { -2.1f, -.9f, .45f, 1.85f })
        {
            for (int depth = 18; depth <= 73; depth += 2)
            {
                Vector3 probe = ApproachPoint(side, depth);
                if (!match.Gate.TryReach(match.Gate.Approach, probe, .8f, out var at) ||
                    Mathf.Abs(at.y - probe.y) > .34f || !NavMesh.FindClosestEdge(at, out var edge, NavMesh.AllAreas) ||
                    edge.distance < .5f || villageMerges.Exists(other => (other - at).sqrMagnitude < .65f * .65f))
                    continue;
                villageMerges.Add(at);
                break;
            }
        }
        if (villageMerges.Count == 0) villageMerges.Add(handoff);
    }

    internal Vector3 ApproachPoint(float side, float depth) => Ground(Structure.World(side, 0, depth));
    internal float Depth(Vector3 at) => Vector3.Dot(Structure.transform.position - at, Structure.Outward);
    internal float Across(Vector3 at) => Vector3.Dot(at - Structure.transform.position, Structure.transform.right);

    internal Vector3 VillageMerge(EnemyController enemy, float side)
    {
        Vector3 best = villageMerges[0];
        float cost = float.PositiveInfinity;
        foreach (var entry in villageMerges)
        {
            float score = Mathf.Abs(Across(entry) - side) +
                Mathf.Max(0f, Depth(enemy.transform.position) - Depth(entry)) * 3f;
            if (!RevenantCrowd.HasRoom(entry, enemy.BodyRadius, enemy.BodyHeight, enemy)) score += 7f;
            if (score >= cost) continue;
            cost = score;
            best = entry;
        }
        return best;
    }

    internal bool TryJoinVillage(EnemyController enemy, out Vector3 entry)
    {
        entry = default;
        Vector3 feet = enemy.transform.position;
        if (!NavMesh.SamplePosition(feet, out var sample, .32f, NavMesh.AllAreas)) return false;
        Vector3 correction = Vector3.ProjectOnPlane(sample.position - feet, Vector3.up);
        if (correction.sqrMagnitude > .22f * .22f ||
            (RevenantCrowd.ClipMove(enemy, feet, correction) - correction).sqrMagnitude > .000025f ||
            (SweepGround(feet, correction, enemy.BodyRadius, enemy.BodyHeight) - correction).sqrMagnitude > .000025f)
            return false;
        // A nearby sample can land on a disconnected shoulder. Confirm
        // a local walkable connection before releasing the ground route.
        foreach (var merge in villageMerges)
        {
            if (NavMesh.Raycast(sample.position, merge, out _, NavMesh.AllAreas)) continue;
            entry = sample.position;
            return true;
        }
        return false;
    }

    internal Vector3 SweepGround(Vector3 feet, Vector3 step, float radius, float height)
    {
        float length = step.magnitude;
        if (length < .0001f) return step;
        Vector3 low = feet + Vector3.up * (radius + .18f);
        Vector3 high = feet + Vector3.up * (height - radius);
        int count = Physics.CapsuleCastNonAlloc(low, high, radius, step / length, routeHits, length,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float allowed = length;
        for (int i = 0; i < count; i++)
        {
            var hit = routeHits[i];
            if (hit.collider is TerrainCollider || hit.normal.y > .65f ||
                hit.collider.GetComponentInParent<EnemyController>() != null) continue;
            allowed = Mathf.Min(allowed, Mathf.Max(0f, hit.distance - .015f));
        }
        return step * (allowed / length);
    }

    bool PlaceAttacker(Vector3 probe, out Vector3 at) { at = Ground(probe); return true; }
    internal bool ChooseStance(EnemyController enemy, out Vector3 at) => frontage.TryChooseStance(enemy, PlaceAttacker, out at);
    internal bool TouchesDoor(EnemyController enemy, bool facing, out Vector3 contact) =>
        frontage.TryContact(enemy, facing, out contact);

    bool Active => match != null && match.State == GameManager.MatchState.Playing &&
        !match.IsPaused && !match.ChoosingBoon && Time.timeScale > 0;

    public void TakeDamage(float amount) => DamageAt(amount, Structure.World(0, 1.4f, -.3f));

    void DamageAt(float amount, Vector3 contact)
    {
        if (!Active || Breached || amount <= 0) return;
        Health = Mathf.Max(0, Health - amount);
        AudioManager.GateImpact(contact, Breached);
        if (Time.time >= nextImpact || Breached)
        {
            FX.Splinters(contact, Structure.Outward);
            nextImpact = Time.time + .13f;
        }
        if (!Breached) return;
        Cinematic = true;
        breachTime = 0;
        openingCuePlayed = false;
        GameHUD.BeginSiegeBreach();
        restoreControl = knight.enabled;
        knight.enabled = false;
        if (knight.TryGetComponent<Rigidbody>(out var body) && !body.isKinematic)
            body.linearVelocity = Vector3.up * body.linearVelocity.y;
        FrameBreach();
    }

    internal void Strike(EnemyController enemy, float damage)
    {
        if (!TouchesDoor(enemy, true, out var contact)) return;
        float pressure = FinalAssault ? 1.12f : Mathf.Lerp(.21f, .49f, OuterProgress);
        DamageAt(damage * pressure, contact);
    }

    void FrameBreach()
    {
        float move = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(breachTime / BreachDuration));
        float jolt = Mathf.Sin(breachTime * 48f) * Mathf.Exp(-breachTime * 13f);
        Vector3 focus = Structure.World(Mathf.Lerp(-.3f, 0f, move), Mathf.Lerp(2.05f, 1.42f, move),
            Mathf.Lerp(.45f, -2.55f, move));
        Vector3 eye = Structure.World(Mathf.Lerp(1.6f, .72f, move) + .06f * jolt,
            Mathf.Lerp(2.55f, 3.05f, move) + .045f * jolt, Mathf.Lerp(7.1f, 9.6f, move));
        cameraRig?.FrameSiege(focus, eye, Mathf.Lerp(53f, 58f, move));
    }

    internal void EndCinematic()
    {
        if (!Cinematic) return;
        Cinematic = false;
        Structure.SetOpen(1);
        cameraRig?.EndSiegeShot();
        if (restoreControl && knight != null) knight.enabled = true;
    }

    void Update()
    {
        if (!Active) return;
        if (!ReinforcementsStopped)
        {
            if (!Breached) HoldSeconds = Mathf.Min(OuterDuration, HoldSeconds + Time.deltaTime);
            else if (!Cinematic) KeepSeconds = Mathf.Min(KeepDuration, KeepSeconds + Time.deltaTime);
        }
        if (Cinematic)
        {
            breachTime += Time.unscaledDeltaTime;
            if (!openingCuePlayed && breachTime >= .12f)
            {
                openingCuePlayed = true;
                AudioManager.GateOpening(Structure.World(0, 1.9f, .28f));
                FX.Dust(Structure.World(-1.85f, .32f, .68f), 1.05f, 12);
                FX.Dust(Structure.World(1.85f, .32f, .68f), 1.05f, 12);
            }
            Structure.SetLeaves(Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.12f, .91f, breachTime)),
                Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.25f, 1.06f, breachTime)));
            FrameBreach();
            if (breachTime >= BreachDuration)
            {
                EndCinematic();
                GameHUD.Banner("THE OUTER GATE HAS FALLEN", ReinforcementsStopped
                    ? "Protect the Keep and clear the survivors." : "Down the stairs! Hold the Keep sanctuary.", 2.8f);
            }
        }
        UpdateStone();
        if (!Cinematic && GameInput.SiegeUseDown) Interact();
    }

    bool At(float x, float y, float inward, float reach) =>
        (knight.transform.position - Structure.World(x, y, inward)).sqrMagnitude < reach * reach;
    bool AtArmory => At(-11.3f, 6.54f, .47f, 2.4f) || At(11.3f, 6.54f, .47f, 2.4f);
    bool AtCradle => At(-.9f, 6.85f, .1f, 2.2f);

    public string InteractionPrompt
    {
        get
        {
            if (!Active || Cinematic) return "";
            string key = GameInput.UsingGamepad ? "B" : "R";
            if (AtCradle)
            {
                if (StonesRemaining == 0) return "Stone supply empty";
                return StoneReady ? $"{key}  Drop stone   {StonesRemaining} left" :
                    $"Loading stone   {StonesRemaining} left";
            }
            if (AtArmory) return knight.Arrows < knight.maxArrows ? $"{key}  Refill quiver" : "Quiver full";
            return "";
        }
    }

    public bool Interact()
    {
        if (!Active || Cinematic) return false;
        if (AtArmory)
        {
            if (knight.AddArrows(knight.maxArrows) <= 0) return false;
            AudioManager.PlayAt("pickup", knight.transform.position);
            return true;
        }
        if (!AtCradle || !StoneReady) return false;
        stoneFall = 0;
        StonesRemaining--;
        stoneReadyAt = Time.time + 2.5f;
        AudioManager.PlayAt("keep_impact", Structure.Cradle.position, .6f);
        return true;
    }

    void UpdateStone()
    {
        var stone = Structure.ReadyStone;
        if (stoneFall < 0)
        {
            if (StoneReady && !stone.gameObject.activeSelf)
            {
                Structure.LoadNextStone();
                stone.localPosition = stoneHome;
                stone.localRotation = stoneRotation;
                stone.gameObject.SetActive(true);
            }
            return;
        }
        stoneFall += Time.deltaTime;
        Structure.Cradle.localRotation = cradleRotation * Quaternion.AngleAxis(-64 *
            Mathf.Sin(Mathf.PI * Mathf.Min(1, stoneFall / .8f)), Vector3.forward);
        Vector3 lip = Structure.World(0, 7.3f, -1.3f);
        Vector3 impact = Ground(Structure.World(0, 0, -3.55f)) + Vector3.up * .35f;
        float flight = Mathf.Clamp01((stoneFall - .23f) / .87f);
        if (stoneFall <= .23f)
            stone.position = Vector3.Lerp(stone.parent.TransformPoint(stoneHome), lip, stoneFall / .23f);
        else stone.position = Vector3.Lerp(lip, impact, flight * flight);
        stone.Rotate(120 * Time.deltaTime, 0, 65 * Time.deltaTime);
        if (flight < 1) return;
        stoneFall = -1;
        stone.gameObject.SetActive(false);
        FX.Dust(impact, 2.5f, 46);
        FX.Shake(.36f);
        AudioManager.PlayAt("keep_impact", impact);
        victims.Clear();
        victims.AddRange(EnemyController.All);
        foreach (var enemy in victims)
            if (enemy != null && !enemy.IsDead && (enemy.transform.position - impact).sqrMagnitude < 3.4f * 3.4f)
                enemy.TakeDamage(22, Vector3.down, 0);
    }
}
