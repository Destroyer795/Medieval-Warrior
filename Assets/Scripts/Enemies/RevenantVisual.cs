using System.Collections.Generic;
using UnityEngine;

// Shared PBR skin variants and skeleton; no instantiated materials or per-frame
// mesh generation. Hair or a fitted helmet adds one rigid draw near the camera;
// armed forms add one palm-mounted sword draw.
public sealed class RevenantVisual : MonoBehaviour
{
    static RevenantAsset roster;
    public static void CacheRoster(RevenantAsset asset)
    {
        if(asset==null||asset.forms==null||asset.forms.Length!=ZombieTypes.Count)
            throw new System.InvalidOperationException("Import the complete Revenant roster before preparing battle");
        roster=asset;
    }
    public static RevenantAsset Roster
    {
        get
        {
            if(roster==null)
            {
                using var timing=BattleLoadMetrics.Measure("Revenant roster synchronous load");
                roster=Resources.Load<RevenantAsset>("Revenants/Roster");
            }
            return roster;
        }
    }
    public SkinnedMeshRenderer Body {get;private set;}
    public RevenantAsset.Form Form {get;private set;}
    public Transform SwordHand {get;private set;}
    public Transform ShieldHand=>leftHand;
    internal Transform ArrowHead => headMount;
    internal MeshFilter ArrowHelmet => helmet != null && helmet.enabled ? helmet.GetComponent<MeshFilter>() : null;
    Transform leftUpper,leftFore,leftHand;
    Transform rightUpper, rightFore;
    EnemyController brain;
    Animator rigAnimator;
    Camera view;
    float nextDistanceCheck;
    Transform chest;
    float reactionAt=-100;
    Vector3 reactionAxis;
    Quaternion chestBeforeRecoil, upperBeforeGuard, foreBeforeGuard, handBeforeGuard;
    bool recoilApplied, guardApplied;
    float guardLowering;
    float pressWeight, pressPhase, pressReach;
    Vector3 pressDirection;
    Quaternion chestBeforePress, headBeforePress, leftArmBeforePress, leftElbowBeforePress,
        rightArmBeforePress, rightElbowBeforePress;
    bool pressApplied;
    bool riseApplied;
    Quaternion leftPalmBeforeRise, rightPalmBeforeRise, pelvisBeforeRise;
    Transform pelvis;
    float huntWeight,huntYaw,huntPitch,grabWeight;
    bool huntApplied;
    Transform reachingUpper,reachingFore;
    int[] openShape={-1,-1},hookShape={-1,-1};
    int reachingSide=-1;
    Vector2 fingersBeforeReach;
    Quaternion chestBeforeHunt,headBeforeHunt,upperBeforeHunt,foreBeforeHunt;
    int level;
    MeshRenderer hair,helmet,sword;
    bool hidden;
    Transform headMount;
    public RevenantGrounding Grounding {get;private set;}
    public RevenantInjuries Injuries {get;private set;}
    public int HairStyle {get;private set;}=-1;
    public int HelmetStyle {get;private set;}=-1;
    public int SwordStyle {get;private set;}=-1;
    public int OutfitPalette {get;private set;}
    public int DetailLevel=>level;
    public Vector3 BladeBase=>SwordHand.TransformPoint(Form.bladeBase);
    public Vector3 BladeTip=>SwordHand.TransformPoint(Form.bladeTip);
    public void SampleBlade(int style,float time,out Vector3 start,out Vector3 end)
    {
        Form.blades[style].Sample(time,out start,out end);
        Vector3 correction=Vector3.up*(Grounding!=null?Grounding.BodyOffset:0);
        start=transform.TransformPoint(start)+correction;end=transform.TransformPoint(end)+correction;
    }
    public static bool Armed(ZombieType type)=>type==ZombieType.Swordsman||type==ZombieType.Bulwark||type==ZombieType.Warlord;
    public static float SegmentDistanceSquared(Vector3 a,Vector3 b,Vector3 c,Vector3 d)
    {
        Vector3 u=b-a,v=d-c,r=a-c;
        float aa=Vector3.Dot(u,u),ee=Vector3.Dot(v,v),bb=Vector3.Dot(u,v),cc=Vector3.Dot(u,r),ff=Vector3.Dot(v,r),s=0,t=0;
        if(aa<.000001f&&ee<.000001f)return r.sqrMagnitude;
        if(aa<.000001f)t=Mathf.Clamp01(ff/ee);
        else if(ee<.000001f)s=Mathf.Clamp01(-cc/aa);
        else
        {
            float denominator=aa*ee-bb*bb;
            if(denominator>.000001f)s=Mathf.Clamp01((bb*ff-cc*ee)/denominator);
            t=(bb*s+ff)/ee;
            if(t<0){t=0;s=Mathf.Clamp01(-cc/aa);}else if(t>1){t=1;s=Mathf.Clamp01((bb-cc)/aa);}
        }
        return (a+u*s-c-v*t).sqrMagnitude;
    }

    public static RevenantVisual Install(GameObject root,ZombieType type)
    {
        using var timing=BattleLoadMetrics.Measure(BattleLoadMetrics.Enabled?"Revenant install "+type:null);
        var data=Roster;
        if(data==null)throw new System.InvalidOperationException("Import the Blender Revenant roster before spawning enemies");
        var visual=root.GetComponent<RevenantVisual>()??root.AddComponent<RevenantVisual>();
        bool refresh=visual.Form!=data.Get(type)||visual.Body==null;
        visual.Form=data.Get(type);
        if(visual.Body==null)
        {
            foreach(var old in root.GetComponentsInChildren<Renderer>())old.enabled=false;
            var transforms=new Dictionary<string,Transform>();
            foreach(var t in root.GetComponentsInChildren<Transform>())transforms[t.name]=t;
            var bones=new Transform[data.bones.Length];
            for(int i=0;i<bones.Length;i++)bones[i]=transforms[data.bones[i]];
            var child=new GameObject("Blender Revenant");child.transform.SetParent(root.transform,false);
            visual.Body=child.AddComponent<SkinnedMeshRenderer>();
            visual.Body.bones=bones;visual.Body.rootBone=transforms["Base HumanPelvis"];
            visual.Body.sharedMaterial=data.skinSurfaces!=null&&data.skinSurfaces.Length>0?data.skinSurfaces[Random.Range(0,data.skinSurfaces.Length)]:data.surface;visual.Body.quality=SkinQuality.Bone4;
            visual.Body.updateWhenOffscreen=false;
            visual.SwordHand=transforms["Base HumanRArmPalm"];
            visual.headMount=transforms["Base HumanHead"];
            visual.leftUpper=transforms["Base HumanLArmUpperarm"];visual.leftFore=transforms["Base HumanLArmForearm"];visual.leftHand=transforms["Base HumanLArmPalm"];
            visual.rightUpper=transforms["Base HumanRArmUpperarm"];visual.rightFore=transforms["Base HumanRArmForearm"];
            visual.pressPhase = Mathf.Repeat(root.GetInstanceID() * .732f, 2f * Mathf.PI);
            visual.brain=root.GetComponent<EnemyController>();
            visual.rigAnimator=root.GetComponent<Animator>();
            visual.chest=transforms["Base HumanRibcage"];
            visual.pelvis=transforms["Base HumanPelvis"];
            visual.Grounding=root.GetComponent<RevenantGrounding>()??root.AddComponent<RevenantGrounding>();
            visual.Grounding.Bind(visual,transforms);
            visual.Injuries=root.GetComponent<RevenantInjuries>()??root.AddComponent<RevenantInjuries>();
            visual.Injuries.Bind(visual,transforms);
        }
        if(refresh)visual.Dress(data,type);
        visual.Body.sharedMesh=visual.Form.mesh;
        if(refresh)
        {
            for(int side=0;side<2;side++)
            {
                string suffix=side==0?"L":"R";
                visual.openShape[side]=visual.Form.mesh.GetBlendShapeIndex("Open"+suffix);
                visual.hookShape[side]=visual.Form.mesh.GetBlendShapeIndex("Hook"+suffix);
            }
            visual.reachingSide=-1;
        }
        visual.Body.localBounds=new Bounds(new Vector3(0,1,0),new Vector3(2.8f,2.8f,2.8f));
        var animator=root.GetComponent<Animator>();
        if(animator!=null&&visual.Form.controller!=null)
        {
            animator.avatar=data.avatar;
            animator.runtimeAnimatorController=visual.Form.controller;
            animator.cullingMode=AnimatorCullingMode.CullUpdateTransforms;
            animator.Rebind();
            animator.Play("Locomotion",0,Random.value);
            animator.Update(0);
        }
        return visual;
    }

    // Paired historical dyes remain readable under night lighting. Primary,
    // trousers and facings have independent atlas tiles, never multiply to black.
    static readonly Color[,] outfits={
        {new Color(.47f,.62f,.73f),new Color(.59f,.36f,.24f),new Color(.81f,.72f,.52f)},
        {new Color(.72f,.32f,.24f),new Color(.48f,.49f,.39f),new Color(.82f,.69f,.43f)},
        {new Color(.72f,.58f,.28f),new Color(.38f,.43f,.49f),new Color(.72f,.43f,.27f)},
        {new Color(.43f,.57f,.35f),new Color(.70f,.62f,.47f),new Color(.57f,.29f,.22f)},
        {new Color(.59f,.43f,.57f),new Color(.51f,.50f,.43f),new Color(.79f,.72f,.53f)},
        {new Color(.80f,.74f,.57f),new Color(.37f,.47f,.57f),new Color(.62f,.34f,.22f)},
        {new Color(.66f,.39f,.24f),new Color(.46f,.55f,.41f),new Color(.75f,.65f,.44f)},
        {new Color(.45f,.54f,.58f),new Color(.66f,.46f,.35f),new Color(.76f,.42f,.31f)}
    };
    void Dress(RevenantAsset data,ZombieType type)
    {
        hidden=false;Body.enabled=true;
        Body.sharedMaterial=data.skinSurfaces[Random.Range(0,data.skinSurfaces.Length)];
        OutfitPalette=Random.Range(0,outfits.GetLength(0));
        var block=new MaterialPropertyBlock();
        block.SetColor("_ClothTint",outfits[OutfitPalette,0]);
        block.SetColor("_TrouserTint",outfits[OutfitPalette,1]);
        block.SetColor("_FacingTint",outfits[OutfitPalette,2]);
        block.SetFloat("_WearApron",Random.value<(type==ZombieType.Runner?.23f:.54f)?1f:0f);
        block.SetFloat("_WearHood",Random.value<(type==ZombieType.Runner?.38f:.62f)?1f:0f);
        block.SetColor("_SkinTint",Color.Lerp(new Color(.87f,.94f,.86f),new Color(1.06f,.92f,.86f),Random.value));
        block.SetColor("_MetalTint",Color.Lerp(new Color(.68f,.74f,.78f),new Color(1.05f,.88f,.65f),Random.value));
        Body.SetPropertyBlock(block);
        float helmetChance=type==ZombieType.Warlord?1:Armed(type)?.85f:type==ZombieType.Brute?.3f:.20f;
        HelmetStyle=Form.helmets!=null&&Form.helmets.Length>0&&Random.value<helmetChance?Random.Range(0,Form.helmets.Length):-1;
        SwordStyle=Armed(type)&&Form.swords!=null&&Form.swords.Length>0?Random.Range(0,Form.swords.Length):-1;
        Mount(ref helmet,"Fitted interchangeable helmet",headMount,HelmetStyle>=0?Form.helmets[HelmetStyle]:null,Body.sharedMaterial,block);
        Mount(ref sword,"Palm mounted interchangeable sword",SwordHand,SwordStyle>=0?Form.swords[SwordStyle]:null,Body.sharedMaterial,block);
        HairStyle=Form.hair==null||Form.hair.Length==0||Random.value<.14f?-1:Random.Range(0,Form.hair.Length);
        var hairBlock=new MaterialPropertyBlock();
        hairBlock.SetColor("_HairTint",Color.Lerp(new Color(.52f,.43f,.34f),new Color(1.50f,1.54f,1.57f),Random.value));
        Mount(ref hair,"Matted hair and beard",headMount,HairStyle>=0?Form.hair[HairStyle]:null,data.hairSurface,hairBlock);
        if(hair!=null)hair.enabled=HairStyle>=0&&HelmetStyle<0;
        level=0;
    }
    static void Mount(ref MeshRenderer renderer,string name,Transform bone,Mesh mesh,Material material,MaterialPropertyBlock block)
    {
        if(renderer==null)
        {
            var child=new GameObject(name);child.transform.SetParent(bone,false);
            child.AddComponent<MeshFilter>();renderer=child.AddComponent<MeshRenderer>();
        }
        renderer.GetComponent<MeshFilter>().sharedMesh=mesh;renderer.sharedMaterial=material;
        renderer.SetPropertyBlock(block);renderer.enabled=mesh!=null;
    }

    internal bool WillAnimate => Body != null && !hidden && rigAnimator != null &&
        rigAnimator.isActiveAndEnabled && Time.timeScale > 0 && Time.deltaTime > 0;

    internal bool CanAdjustPose => WillAnimate &&
        (Body.isVisible || rigAnimator.cullingMode == AnimatorCullingMode.AlwaysAnimate);

    void Update()
    {
        if (!WillAnimate) return;
        if (riseApplied)
        {
            pelvis.localRotation = pelvisBeforeRise;
            leftHand.localRotation = leftPalmBeforeRise;
            SwordHand.localRotation = rightPalmBeforeRise;
            riseApplied = false;
        }
        // Remove the previous frame's layers before Animator evaluation. Some
        // culled/transition frames do not update every authored Transform.
        if (pressApplied)
        {
            chest.localRotation = chestBeforePress;
            headMount.localRotation = headBeforePress;
            leftUpper.localRotation = leftArmBeforePress;
            leftFore.localRotation = leftElbowBeforePress;
            rightUpper.localRotation = rightArmBeforePress;
            rightFore.localRotation = rightElbowBeforePress;
            pressApplied = false;
        }
        if (guardApplied)
        {
            leftUpper.localRotation = upperBeforeGuard;
            leftFore.localRotation = foreBeforeGuard;
            leftHand.localRotation = handBeforeGuard;
            guardApplied = false;
        }
        if (recoilApplied)
        {
            chest.localRotation = chestBeforeRecoil;
            recoilApplied = false;
        }
        if(huntApplied)
        {
            if(reachingSide>=0)
            {
                Body.SetBlendShapeWeight(openShape[reachingSide],fingersBeforeReach.x);
                Body.SetBlendShapeWeight(hookShape[reachingSide],fingersBeforeReach.y);
                reachingSide=-1;
            }
            chest.localRotation=chestBeforeHunt;
            headMount.localRotation=headBeforeHunt;
            if(reachingUpper!=null)
            {
                reachingUpper.localRotation=upperBeforeHunt;
                reachingFore.localRotation=foreBeforeHunt;
            }
            huntApplied=false;
        }
    }

    void LateUpdate()
    {
        if(Body==null||hidden)return;
        if(Time.time>=nextDistanceCheck)
        {
            nextDistanceCheck=Time.time+.23f;
            if(view==null)view=Camera.main;
            if(view!=null)
            {
                float distance=(view.transform.position-transform.position).sqrMagnitude;
                // Hysteresis avoids switching repeatedly at a threshold.
                int wanted=distance>(level==2?34*34:39*39)?2:distance>(level>0?16*16:20*20)?1:0;
                var mesh=wanted==2?Form.lod2:wanted==1?Form.lod1:Form.mesh;
                if(mesh!=null&&Body.sharedMesh!=mesh){Body.sharedMesh=mesh;level=wanted;}
                if(hair!=null)hair.enabled=level<2&&HairStyle>=0&&HelmetStyle<0;
                if(helmet!=null)helmet.enabled=level<2&&HelmetStyle>=0;
            }
        }
        if (brain == null || brain.IsDead) return;
        if (brain.SiegeRise >= 0f)
        {
            if (WillAnimate) PoseSiegeRise(brain.SiegeRise);
            return;
        }
        if (!CanAdjustPose) return;
        PoseClosingChase();
        // Match the authored charge/strike/fall while the overlay is absent.
        // Apply recovery before the shield solve so the shield stays outward.
        float phase=(Time.time-reactionAt)/.18f;
        if(phase>=0&&phase<1)
        {
            chestBeforeRecoil = chest.localRotation;
            recoilApplied = true;
            float recoil=Mathf.Sin(phase*Mathf.PI)*Mathf.Exp(-phase*1.25f)*8;
            chest.rotation=Quaternion.AngleAxis(recoil,reactionAxis)*chest.rotation;
        }
        if (Form.type == ZombieType.Bulwark) PoseLoweredShield();
        PoseCrowdPressure();
    }

    void PoseClosingChase()
    {
        if(level!=0||brain.player==null||brain.IsStaggered||brain.PressingCrowd||brain.Emerging)
        {
            huntWeight=grabWeight=0;return;
        }
        // Aim using the actual approach angle. A flanker looking across the
        // player or a soldier charging a gate keeps its authored carry.
        bool closing=brain.PursuingKnight&&brain.GaitSpeed>=.1f;
        if(!closing&&huntWeight<=0){grabWeight=0;return;}
        Vector3 target=brain.player.position+Vector3.up*1.32f;
        Vector3 local=transform.InverseTransformDirection(target-headMount.position);
        float distance=Mathf.Sqrt(local.x*local.x+local.z*local.z);
        float yaw=Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg;
        float range=1-Mathf.InverseLerp(3f,9f,distance);
        float facing=1-Mathf.InverseLerp(25f,65f,Mathf.Abs(yaw));
        float blend=1-Mathf.Exp(-10*Time.deltaTime);
        huntYaw=Mathf.Lerp(huntYaw,Mathf.Clamp(yaw,-34f,34f),blend);
        huntPitch=Mathf.Lerp(huntPitch,Mathf.Clamp(-Mathf.Atan2(local.y,Mathf.Max(.1f,distance))*Mathf.Rad2Deg,-16f,19f),blend);
        huntWeight=closing?Mathf.Lerp(huntWeight,range*facing*Mathf.Clamp01(brain.GaitSpeed/Form.compactSpeed),blend)
            :Mathf.MoveTowards(huntWeight,0,Time.deltaTime*12f);
        if(huntWeight<.01f){grabWeight=0;return;}
        // A melee pursuer raises one hand on the last approach to contact.
        // Turning away or entering the authored strike releases that hand.
        bool canGrab=!Armed(Form.type)&&Form.type!=ZombieType.Spitter;
        float reachRange=brain.Stats.attackRange;
        float finalStep=Mathf.SmoothStep(0,1,Mathf.InverseLerp(reachRange+1.5f,reachRange+.30f,distance));
        float intent=closing&&canGrab?finalStep*facing:0;
        grabWeight=Mathf.MoveTowards(grabWeight,intent,Time.deltaTime*(closing?8f:12f));
        bool left=pressPhase<Mathf.PI;
        chestBeforeHunt=chest.localRotation;headBeforeHunt=headMount.localRotation;
        huntApplied=true;reachingUpper=null;
        Quaternion face=headMount.rotation;
        float lead=left?1:-1;
        // Fix on the target over several steps. Lower and turn a single
        // shoulder into the approach while the face stays aimed at the knight.
        float twist=canGrab?lead*Mathf.Lerp(7,12,grabWeight):0;
        chest.rotation=Quaternion.AngleAxis((canGrab?lead*4:0)*huntWeight,transform.forward)*
            Quaternion.AngleAxis(huntWeight*2.5f*grabWeight,transform.right)*
            Quaternion.AngleAxis((huntYaw*.24f+twist)*huntWeight,transform.up)*chest.rotation;
        headMount.rotation=Quaternion.AngleAxis(huntYaw*huntWeight,transform.up)*
            Quaternion.AngleAxis(huntPitch*huntWeight,transform.right)*face;
        if(!canGrab||grabWeight<.01f)return;
        reachingUpper=left?leftUpper:rightUpper;reachingFore=left?leftFore:rightFore;
        Transform hand=left?leftHand:SwordHand;
        upperBeforeHunt=reachingUpper.localRotation;foreBeforeHunt=reachingFore.localRotation;
        Vector3 shoulder=reachingUpper.position;
        float length=Vector3.Distance(shoulder,reachingFore.position)+Vector3.Distance(reachingFore.position,hand.position);
        var direction=(target-shoulder).normalized;
        var reach=shoulder+direction*(length*.96f);
        // Keep the captured elbow drive until the final step; casting a hand
        // at long range used to flatten every backswing into the same pose.
        var elbow=reachingFore.position+transform.right*(left?-.065f:.065f);
        PoseMath.Arm(reachingUpper,reachingFore,hand,reach,elbow,huntWeight*grabWeight);
        int side=left?0:1;
        if(openShape[side]>=0&&hookShape[side]>=0)
        {
            reachingSide=side;
            fingersBeforeReach=new Vector2(Body.GetBlendShapeWeight(openShape[side]),Body.GetBlendShapeWeight(hookShape[side]));
            float opening=huntWeight*grabWeight;
            Body.SetBlendShapeWeight(openShape[side],Mathf.Lerp(fingersBeforeReach.x,100,opening));
            Body.SetBlendShapeWeight(hookShape[side],fingersBeforeReach.y*(1-opening));
        }
    }

    void PoseCrowdPressure()
    {
        bool pressing = brain.PressingCrowd && !brain.IsAttacking && !brain.IsStaggered;
        pressWeight = Mathf.MoveTowards(pressWeight, pressing ? 1f : 0f, Time.deltaTime * (pressing ? 6f : 12f));
        if (pressWeight <= 0f || brain.IsAttacking || brain.IsStaggered) return;
        if (pressing)
        {
            pressReach = brain.CrowdPressReach;
            pressDirection = Vector3.Slerp(transform.forward, brain.CrowdPressDirection, .55f).normalized;
        }
        pressApplied = true;
        chestBeforePress = chest.localRotation;
        headBeforePress = headMount.localRotation;
        leftArmBeforePress = leftUpper.localRotation;
        leftElbowBeforePress = leftFore.localRotation;
        rightArmBeforePress = rightUpper.localRotation;
        rightElbowBeforePress = rightFore.localRotation;
        float phase = Time.time * (4.5f + .22f * pressPhase) + pressPhase;
        float strain = .5f + .5f * Mathf.Sin(phase);
        Vector3 across = Vector3.Cross(Vector3.up, pressDirection).normalized;
        chest.rotation = Quaternion.AngleAxis(pressWeight * (6f + 6f * strain), across) * chest.rotation;
        headMount.rotation = Quaternion.AngleAxis(pressWeight * (-5f + 3f * Mathf.Sin(phase * 1.7f)), across) *
                            headMount.rotation;

        // The free arms alternate between bracing low and reaching forward.
        // Keep swords down and shields on their supported wrist poses.
        if (Form.type != ZombieType.Bulwark)
            BraceArm(leftUpper, leftFore, leftHand, across, -1, strain);
        if (!Armed(Form.type))
            BraceArm(rightUpper, rightFore, SwordHand, across, 1, 1f - strain);
    }

    void BraceArm(Transform upper, Transform fore, Transform palm, Vector3 across, float side, float strain)
    {
        float size = transform.localScale.y;
        Vector3 target = transform.position + Vector3.up * ((1.13f + .23f * strain) * size) +
                         pressDirection * (pressReach * (.62f + .33f * strain)) + across * (side * .24f * size);
        Vector3 elbow = transform.position + Vector3.up * (.95f * size) + across * (side * .64f * size);
        PoseMath.Arm(upper, fore, palm, target, elbow, pressWeight * (.42f + .52f * strain));
    }

    void PoseSiegeRise(float phase)
    {
        pressApplied = riseApplied = true;
        chestBeforePress = chest.localRotation;
        headBeforePress = headMount.localRotation;
        leftArmBeforePress = leftUpper.localRotation;
        leftElbowBeforePress = leftFore.localRotation;
        rightArmBeforePress = rightUpper.localRotation;
        rightElbowBeforePress = rightFore.localRotation;
        leftPalmBeforeRise = leftHand.localRotation;
        rightPalmBeforeRise = SwordHand.localRotation;
        pelvisBeforeRise = pelvis.localRotation;

        float weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.67f, .98f, phase));
        float lead = pressPhase < Mathf.PI ? -1f : 1f;
        pelvis.rotation = Quaternion.AngleAxis(weight * (10f + 4f * lead), transform.right) * pelvis.rotation;
        chest.rotation = Quaternion.AngleAxis(weight * (35f + 7f * Mathf.Sin(phase * 9f)), transform.right) * chest.rotation;
        headMount.rotation = Quaternion.AngleAxis(weight * (-18f - 11f * Mathf.Sin(phase * 4f)), transform.right) *
            headMount.rotation;
        Plant(leftUpper, leftFore, leftHand, -1f);
        if (!Armed(Form.type)) Plant(rightUpper, rightFore, SwordHand, 1f);

        void Plant(Transform upper, Transform fore, Transform palm, float side)
        {
            float size = transform.localScale.y;
            float delay = side == lead ? 0f : .10f;
            float plant = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.08f + delay, .32f + delay, phase));
            float pull = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f + delay, .75f + delay, phase));
            Vector3 at = brain.SpawnFoot + transform.right * (side * .31f * size) +
                transform.forward * (Mathf.Lerp(.52f, .25f, pull) * size);
            at.y += size * (.08f + .17f * (1f - plant) + .28f * pull);
            Vector3 elbow = upper.position + transform.right * (side * .37f * size) - transform.forward * .12f;
            float influence = weight * plant;
            if (influence < .01f) return;
            PoseMath.Arm(upper, fore, palm, at, elbow, influence);
            var grip = side < 0f ? Form.left : Form.right;
            Quaternion groundPalm = transform.rotation *
                Quaternion.Inverse(Quaternion.LookRotation(grip.distal, grip.dorsal));
            palm.rotation = Quaternion.Slerp(palm.rotation,
                PoseMath.WristRotation(fore, palm, groundPalm, grip.distal), influence);
        }
    }

    void PoseLoweredShield()
    {
        float target = !brain.IsAttacking && !brain.GuardRaised ? 1f : 0f;
        guardLowering = Mathf.MoveTowards(guardLowering, target, Time.deltaTime / .18f);
        if (guardLowering <= 0f) return;
        guardApplied = true;
        upperBeforeGuard = leftUpper.localRotation;
        foreBeforeGuard = leftFore.localRotation;
        handBeforeGuard = leftHand.localRotation;

        // Preserve the animated elbow's roll. Reconstructing its bend plane
        // from blended joint positions can flip the roll near an extended arm.
        PoseMath.Arm(leftUpper, leftFore, leftHand,
            transform.TransformPoint(new Vector3(-.34f, 1.00f, .22f)),
            transform.TransformPoint(new Vector3(-.52f, 1.20f, .02f)));
        var outward = transform.rotation * PoseMath.AlongBlade(Vector3.up, Vector3.forward) *
            Quaternion.Inverse(Form.left.rotation);
        PoseMath.SetWrist(leftFore, leftHand, outward, Form.left.distal, Form.leftWristRest);

        float weight = Mathf.SmoothStep(0f, 1f, guardLowering);
        leftUpper.localRotation = Quaternion.Slerp(upperBeforeGuard, leftUpper.localRotation, weight);
        leftFore.localRotation = Quaternion.Slerp(foreBeforeGuard, leftFore.localRotation, weight);
        leftHand.localRotation = Quaternion.Slerp(handBeforeGuard, leftHand.localRotation, weight);
    }
    public void React(Vector3 direction)
    {
        reactionAt=Time.time;
        reactionAxis=Vector3.Cross(Vector3.up,Vector3.ProjectOnPlane(direction,Vector3.up)).normalized;
        if(reactionAxis.sqrMagnitude<.1f)reactionAxis=transform.right;
    }
    public void HideSurfaces()
    {
        hidden=true;
        if(Body!=null)Body.enabled=false;
        if(hair!=null)hair.enabled=false;
        if(helmet!=null)helmet.enabled=false;
        if(sword!=null)sword.enabled=false;
    }
}
