using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Generic, baked skeletal animation. Does not mix humanoid muscle curves with
// Transform curves: all joints, pelvis travel and foot contacts are explicit.
public static class RevenantAnimationBuilder
{
    const string Dir="Assets/Resources/Revenants/Animations";
    static Vector3 V(float x,float y,float z)=>new Vector3(x,y,z);
    static float Ease(float x){x=Mathf.Clamp01(x);return x*x*(3-2*x);}
    static Vector3 Hermite(Vector3 a,Vector3 b,Vector3 va,Vector3 vb,float t)
    {
        float t2=t*t,t3=t2*t;
        return (2*t3-3*t2+1)*a+(t3-2*t2+t)*va+(-2*t3+3*t2)*b+(t3-t2)*vb;
    }
    static Vector3 Flight(Vector3 rest,Vector3 wind,Vector3 contact,Vector3 follow,float time,float impact,float lead)
    {
        float release=impact-lead,carry=impact+.14f,end=impact+.55f;
        if(time<release)return Vector3.Lerp(rest,wind,Ease(time/release));
        if(time<carry)
        {
            // Meet the contact key at the same clip time even when the release
            // and follow-through take different amounts of time.
            var velocity=(follow-wind)/(carry-release);
            return time<impact
                ? Hermite(wind,contact,Vector3.zero,velocity*lead,(time-release)/lead)
                : Hermite(contact,follow,velocity*(carry-impact),Vector3.zero,(time-impact)/(carry-impact));
        }
        return Vector3.Lerp(follow,rest,Ease((time-carry)/(end-carry)));
    }
    static float Lead(int style,float impact)=>Mathf.Min(impact*.58f,style switch
    {
        1=>.105f, 2=>.185f, 3=>.165f, 4=>.145f, _=>.14f
    });
    static AnimationClip Save(AnimationClip clip,string label)
    {
        clip.name=label;clip.frameRate=60;clip.EnsureQuaternionContinuity();
        string path=Dir+"/"+label+".anim";var existing=AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if(existing==null)AssetDatabase.CreateAsset(clip,path);
        else{EditorUtility.CopySerialized(clip,existing);UnityEngine.Object.DestroyImmediate(clip);clip=existing;}
        EditorUtility.SetDirty(clip);return clip;
    }
    [Serializable] public class ActionFrame {public float time,leftGrip,rightGrip;public Matrix4x4[] frames;}
    [Serializable] public class ActionData {public string name,form;public float duration;public ActionFrame[] samples;}
    [Serializable] public class ActionExport {public ActionData[] actions;}
    public static void Build(RevenantAsset data,RevenantBuilder.Rig rig)
    {
        Directory.CreateDirectory(Dir);AssetDatabase.Refresh();var actions=new List<ActionData>();
        RevenantHandShapes.Build(data);
        RevenantAnimationOptimization.Begin();
        var go=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(RevenantBuilder.Source));
        go.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);go.transform.localScale=Vector3.one;
        var animator=go.GetComponent<Animator>();animator.enabled=false;animator.avatar=null;
        var all=go.GetComponentsInChildren<Transform>();
        Transform Bone(string n)=>all.First(t=>t.name=="Base Human"+n);
        var tracked=rig.bones.Select(b=>all.First(t=>t.name==b.name)).ToArray();
        var restRot=tracked.Select(t=>t.localRotation).ToArray();var restPos=tracked.Select(t=>t.localPosition).ToArray();
        var pelvis=Bone("Pelvis");var spine=Bone("Spine2");var head=Bone("Head");
        var rib=Bone("Ribcage");var neck=Bone("Neck");
        var lumbar=Bone("Spine1");
        var lumbarRest=lumbar.localRotation;var spineRest=spine.localRotation;
        var ribRest=rib.localRotation;var neckRest=neck.localRotation;var headForward=head.rotation;
        var ru=Bone("RArmUpperarm");var rf=Bone("RArmForearm");var rh=Bone("RArmPalm");
        var lu=Bone("LArmUpperarm");var lf=Bone("LArmForearm");var lh=Bone("LArmPalm");
        var leftCollar=Bone("LArmCollarbone");var rightCollar=Bone("RArmCollarbone");
        var feet=new[]{Bone("LLegFoot"),Bone("RFoot")};
        var toes=new[]{Bone("LLegDigit11"),Bone("RDigit11")};
        var standingFeet=feet.Select(f=>f.rotation).ToArray();
        var standingToes=toes.Select(t=>t.localRotation).ToArray();
        var thighs=new[]{Bone("LLegThigh"),Bone("RThigh")};
        var calves=new[]{Bone("LLegCalf"),Bone("RCalf")};
        float legLength=Vector3.Distance(thighs[0].position,calves[0].position)+Vector3.Distance(calves[0].position,feet[0].position);
        var rightRest=rh.localRotation;var leftRest=lh.localRotation;
        var sprintCapture=new RevenantPursuitCapture();
        using var capture=new RevenantMotionCapture(rig);
        foreach(var name in new[]{"Z_Idle","Z_Walk_InPlace","Z_Walk1_InPlace","Z_Attack","Z_FallingBack","Z_FallingForward"})capture.Get(name);
        var soleVertices=Array.Empty<Vector3>();var soleWeights=Array.Empty<BoneWeight>();
        Vector2 SoleFloors()
        {
            var matrices=tracked.Select((b,i)=>b.localToWorldMatrix*rig.bones[i].frame.inverse).ToArray();
            var floors=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
            for(int i=0;i<soleVertices.Length;i++)
            {
                var p=soleVertices[i];var w=soleWeights[i];
                var q=matrices[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0+matrices[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1+matrices[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2+matrices[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
                int side=p.x<0?0:1;
                floors[side]=Mathf.Min(floors[side],q.y);
            }
            return floors;
        }
        float SoleFloor(){var floors=SoleFloors();return Mathf.Min(floors.x,floors.y);}
        void PlantFeet()=>pelvis.position-=Vector3.up*SoleFloor();
        void Reset(){for(int i=0;i<tracked.Length;i++){tracked[i].localRotation=restRot[i];tracked[i].localPosition=restPos[i];}}
        void ArmedArm(Transform u,Transform f,Transform h,Vector3 goal,Vector3 hint,Vector3 blade,RevenantAsset.Grip grip,Quaternion wrist,bool shield=false)
        {
            PoseMath.ArmStable(u,f,h,goal,hint);
            // The anatomical grip and wrist limiter keep the palm aligned with
            // the handle. The left shield uses its outward-facing grip frame.
            Vector3 palm=Vector3.ProjectOnPlane(h.position-f.position,blade.normalized).normalized;
            float chirality=Mathf.Sign(Vector3.Dot(Vector3.Cross(grip.along,grip.distal),grip.normal));
            Vector3 normal=shield?Vector3.forward:Vector3.Cross(blade.normalized,palm).normalized*chirality;
            PoseMath.SetWrist(f,h,PoseMath.AlongBlade(blade,normal)*Quaternion.Inverse(grip.rotation),grip.distal,wrist);
        }
        AnimationClip Bake(string form,string label,float duration,bool loop,Action<float> pose,int bladeStyle=-1,Func<float,int,float> fingers=null)
        {
            var clip=new AnimationClip();int frames=Mathf.CeilToInt(duration*60);
            var curves=tracked.Select(t=>Enumerable.Range(0,7).Select(_=>new AnimationCurve()).ToArray()).ToArray();
            var previous=new Quaternion[tracked.Length];var export=new List<ActionFrame>();
            var shapes=new[]{new AnimationCurve(),new AnimationCurve(),new AnimationCurve(),new AnimationCurve()};
            var forearms=new[]{lf,rf};var previousRoll=new Quaternion[2];var previousHands=new Quaternion[2];
            var anatomy=form!="Shared"?data.forms.First(f=>f.type.ToString()==form):null;
            bool strike=bladeStyle>=0;
            bool walk=label.EndsWith("_Walk");var footSamples=new List<Vector3[]>();
            var bladeStart=new List<Vector3>();var bladeEnd=new List<Vector3>();
            for(int i=0;i<=frames;i++)
            {
                float t=duration*i/frames;Reset();pose(loop&&i==frames?0:t);
                if(!loop&&label.StartsWith(form+"_")&&form!="Shared")
                {
                    for(int side=0;side<2;side++)
                    {
                        var fore=forearms[side];var hand=side==0?lh:rh;
                        var grip=side==0?anatomy.left:anatomy.right;var wrist=side==0?leftRest:rightRest;
                        if(i>0)
                        {
                            // Filter the desired world orientation before the
                            // anatomical solve. A parallel blade/arm cannot turn
                            // the wrist through half a revolution in one frame.
                            var desired=Quaternion.RotateTowards(previousHands[side],hand.rotation,1800*duration/frames);
                            PoseMath.SetWrist(fore,hand,desired,grip.distal,wrist);
                            var wanted=hand.rotation;var axis=(hand.position-fore.position).normalized;
                            var localAxis=fore.InverseTransformDirection(axis);
                            var aligned=Quaternion.FromToRotation(previousRoll[side]*localAxis,axis)*previousRoll[side];
                            fore.rotation=Quaternion.RotateTowards(aligned,fore.rotation,900*duration/frames);hand.rotation=wanted;
                        }
                        previousRoll[side]=fore.rotation;
                        previousHands[side]=hand.rotation;
                    }
                }
                for(int j=0;j<tracked.Length;j++)
                {
                    var q=tracked[j].localRotation;
                    if(i>0&&Quaternion.Dot(q,previous[j])<0)q=new Quaternion(-q.x,-q.y,-q.z,-q.w);
                    previous[j]=q;
                    for(int axis=0;axis<4;axis++)curves[j][axis].AddKey(t,q[axis]);
                    var p=tracked[j].localPosition;for(int axis=0;axis<3;axis++)curves[j][axis+4].AddKey(t,p[axis]);
                }
                float leftGrip=0,rightGrip=0;
                if(fingers!=null)
                {
                    float phase=loop&&i==frames?0:t/duration;
                    leftGrip=fingers(phase,0);rightGrip=fingers(phase,1);
                    for(int side=0;side<2;side++)
                    {
                        float grip=side==0?leftGrip:rightGrip;
                        shapes[side*2].AddKey(t,100*Mathf.Max(0,grip));
                        shapes[side*2+1].AddKey(t,100*Mathf.Max(0,-grip));
                    }
                }
                if(i%2==0||i==frames)export.Add(new ActionFrame{time=t,leftGrip=leftGrip,rightGrip=rightGrip,frames=tracked.Select(b=>b.localToWorldMatrix).ToArray()});
                if(strike){bladeStart.Add(rh.TransformPoint(anatomy.bladeBase));bladeEnd.Add(rh.TransformPoint(anatomy.bladeTip));}
                if(walk)footSamples.Add(feet.Select(f=>f.position).ToArray());
            }
            for(int j=0;j<tracked.Length;j++)
            {
                string path=AnimationUtility.CalculateTransformPath(tracked[j],go.transform);
                for(int c=0;c<7;c++)
                {
                    var curve=curves[j][c];
                    // Curves with constant bind offsets need only two keys.
                    if(curve.keys.All(k=>Mathf.Abs(k.value-curve[0].value)<.00001f))curve=AnimationCurve.Linear(0,curve[0].value,duration,curve[0].value);
                    for(int k=0;k<curve.length;k++)
                    {
                        AnimationUtility.SetKeyLeftTangentMode(curve,k,AnimationUtility.TangentMode.ClampedAuto);
                        AnimationUtility.SetKeyRightTangentMode(curve,k,AnimationUtility.TangentMode.ClampedAuto);
                    }
                    string property=c<4?"m_LocalRotation."+"xyzw"[c]:"m_LocalPosition."+"xyz"[c-4];
                    AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),property),curve);
                }
            }
            var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=loop;settings.startTime=0;settings.stopTime=duration;AnimationUtility.SetAnimationClipSettings(clip,settings);
            if(strike)
                anatomy.blades[bladeStyle]=new RevenantAsset.BladeTrack{duration=duration,start=bladeStart.ToArray(),end=bladeEnd.ToArray()};
            if(walk)
            {
                // Measure the backwards speed of the low, supporting foot.
                // A slow shamble and a run have very different authored strides.
                var velocities=new List<float>();float dt=duration/frames;
                for(int side=0;side<2;side++)
                {
                    float floor=footSamples.Min(p=>p[side].y);
                    for(int i=1;i<footSamples.Count;i++)
                    {
                        float footSpeed=(footSamples[i-1][side].z-footSamples[i][side].z)/dt;
                        if(footSpeed>.1f&&footSamples[i-1][side].y<floor+.045f)velocities.Add(footSpeed);
                    }
                }
                if(velocities.Count==0)throw new Exception("No stance velocity found for "+label);
                velocities.Sort();float speed=velocities[velocities.Count/2];var entry=data.forms.First(f=>f.type.ToString()==form);
                entry.walkSpeed=speed;
            }
            actions.Add(new ActionData{name=label,form=form,duration=duration,samples=export.ToArray()});
            clip.name=label;
            if(fingers!=null)
                for(int i=0;i<shapes.Length;i++)
                    if(RevenantHandShapes.Free(anatomy.type,i/2))
                        AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve("Blender Revenant",typeof(SkinnedMeshRenderer),
                            "blendShape."+RevenantHandShapes.Name(i/2,i%2==0)),shapes[i]);
            RevenantAnimationOptimization.ReduceVerified(clip,go,tracked);
            return Save(clip,label);
        }
        var deathClips=new AnimationClip[2];
        for(int n=0;n<2;n++)
        {
            string motion=n==0?"Z_FallingBack":"Z_FallingForward";
            deathClips[n]=Bake("Shared",n==0?"Revenant_DeathBack":"Revenant_DeathForward",capture.Get(motion).length,false,t=>capture.Apply(motion,t,tracked));
        }
        foreach(var form in data.forms)
        {
            bool armed=RevenantVisual.Armed(form.type);float impact=ZombieTypes.Get(form.type).windup;
            var v=form.mesh.vertices;var w=form.mesh.boneWeights;
            var sole=Enumerable.Range(0,v.Length).Where(i=>v[i].y<.11f&&(rig.bones[w[i].boneIndex0].name.Contains("Foot")||rig.bones[w[i].boneIndex0].name.EndsWith("Digit11"))).ToArray();
            soleVertices=sole.Select(i=>v[i]).ToArray();soleWeights=sole.Select(i=>w[i]).ToArray();
            if(soleVertices.Length<8)throw new Exception("Missing anatomical sole probes: "+form.type);
            float SolePitch(int side)
            {
                var pads=soleVertices.Where(p=>(p.x<0)==(side==0)).ToArray();
                float back=pads.Min(p=>p.z),length=pads.Max(p=>p.z)-back;
                var heel=pads.Where(p=>p.z<back+.28f*length).OrderBy(p=>p.y).First();
                var ball=pads.Where(p=>p.z>back+.65f*length).OrderBy(p=>p.y).First();
                return Mathf.Atan2(ball.y-heel.y,ball.z-heel.z)*Mathf.Rad2Deg;
            }
            var solePitch=new[]{SolePitch(0),SolePitch(1)};
            void Claw(Transform u,Transform f,Transform h,Vector3 goal,float side,float roll,RevenantAsset.Grip grip,Quaternion wrist,Vector3? elbowHint=null)
            {
                PoseMath.ArmStable(u,f,h,goal,elbowHint??V(side*.39f,1.04f,-.095f));
                var direction=((h.position-f.position).normalized+V(0,-.055f,.10f)).normalized;
                // Follow the forearm from a thumb-up grip and roll into the
                // stroke. In guard both palms rest toward the body.
                var neutral=Quaternion.FromToRotation(Vector3.forward,direction)*V(side,.16f,0);
                var dorsal=Quaternion.AngleAxis(side*roll,direction)*neutral;
                var localDorsal=grip.dorsal.sqrMagnitude>.5f?grip.dorsal:grip.normal*side;
                var desired=Quaternion.LookRotation(dorsal,direction)*Quaternion.Inverse(Quaternion.LookRotation(localDorsal,grip.distal));
                PoseMath.SetWrist(f,h,desired,grip.distal,wrist);
            }
            void Arms(float t,int style,bool attack,float swing=0)
            {
                float lead=Lead(style,impact);
                Vector3 Arc(Vector3 rest,Vector3 wind,Vector3 contact,Vector3 follow)=>Flight(rest,wind,contact,follow,t,impact,lead);
                float spread=form.type switch {ZombieType.Brute=>.37f,ZombieType.Bloater=>.34f,_=>.285f};
                var right=V(spread,1.095f,.14f)+V(0,swing*.018f,swing*.10f);
                var left=V(-spread,1.065f,.08f)-V(0,swing*.018f,swing*.10f);
                var rolls=Vector3.zero;
                if(armed)
                {
                    var rest=V(.32f,1.21f,.20f)+V(0,.012f*swing,.018f*swing);
                    var bladeRest=V(.05f,.97f,.24f);
                    var goal=rest;var blade=bladeRest;var hint=V(.48f,1.19f,-.04f);
                    if(attack)
                    {
                        (Vector3 wind,Vector3 contact,Vector3 follow,Vector3 edgeWind,Vector3 edgeContact,Vector3 edgeFollow) stroke=style switch
                        {
                            0 => (V(.34f,1.57f,.02f), V(.07f,1.20f,.43f), V(-.19f,1.06f,.32f),
                                  V(.05f,.70f,-.70f), V(-.33f,-.12f,.94f), V(-.68f,-.64f,.40f)),
                            1 => (V(.41f,1.11f,-.04f), V(.14f,1.19f,.48f), V(.12f,1.17f,.50f),
                                  V(.14f,.16f,1), V(-.09f,-.08f,1), V(-.12f,-.11f,1)),
                            2 => (V(.11f,1.03f,.20f), V(.04f,1.17f,.46f), V(.45f,1.42f,.30f),
                                  V(-.72f,-.66f,.30f), V(-.08f,.08f,1), V(.73f,.57f,.40f)),
                            _ => (V(.22f,1.76f,-.04f), V(.13f,1.31f,.46f), V(.18f,.98f,.35f),
                                  V(.03f,.81f,-.58f), V(-.05f,-.50f,.86f), V(-.03f,-.92f,.39f))
                        };
                        if(form.type==ZombieType.Warlord)
                        {
                            // Aim down into the warrior's reach from the taller rig.
                            stroke.contact.y-=.095f;
                            if(style==1)
                            {
                                stroke.edgeWind=V(-.22f,-.52f,.86f);
                                stroke.edgeContact=V(-.22f,-.82f,.87f);
                                stroke.edgeFollow=V(-.18f,-.84f,.89f);
                            }
                            else if(style==2)
                            {
                                stroke.contact=V(.04f,1.13f,.49f);
                                stroke.edgeContact=V(-.19f,-.95f,.74f);
                                stroke.edgeFollow=V(.69f,-.09f,.55f);
                            }
                            else
                            {
                                stroke.edgeContact.y-=style==3?.20f:.52f;
                                stroke.edgeFollow.y-=.18f;
                            }
                        }
                        goal=Arc(rest,stroke.wind,stroke.contact,stroke.follow);
                        blade=Arc(bladeRest,stroke.edgeWind,stroke.edgeContact,stroke.edgeFollow);
                        hint=Arc(hint,V(.52f,1.42f,.01f),V(.34f,1.07f,.01f),V(.39f,1.08f,0));
                    }
                    ArmedArm(ru,rf,rh,goal,hint,blade,form.right,rightRest);
                    if(form.type==ZombieType.Bulwark)
                    {
                        var guard=V(-.30f,1.25f,.27f);
                        if(attack)guard=Arc(guard,V(-.30f,1.26f,.29f),V(-.40f,1.07f,.16f),V(-.40f,1.07f,.15f));
                        ArmedArm(lu,lf,lh,guard,V(-.52f,1.22f,.02f),Vector3.up,form.left,leftRest,true);
                    }
                    else
                    {
                        if(attack)left=Arc(left,V(-.30f,1.22f,.23f),V(-.37f,1.12f,.19f),V(-.43f,1.10f,.08f));
                        Claw(lu,lf,lh,left,-1,0,form.left,leftRest);
                    }
                    return;
                }
                if(attack)
                {
                    (Vector3 windR,Vector3 hitR,Vector3 carryR,Vector3 windL,Vector3 hitL,Vector3 carryL,Vector3 wristRoll) stroke;
                    if(form.type==ZombieType.Spitter)
                        stroke=style switch
                        {
                            // Throat clutch, low retch, and a side-on spit.
                            0 => (V(.12f,1.48f,.22f), V(.29f,1.32f,.33f), V(.34f,1.14f,.20f),
                                  V(-.19f,1.13f,.23f), V(-.32f,1.10f,.16f), V(-.30f,1.07f,.12f),
                                  V(15,12,0)),
                            1 => (V(.25f,1.03f,.20f), V(.43f,1.01f,.19f), V(.38f,1.07f,.15f),
                                  V(-.22f,1.08f,.17f), V(-.39f,1.07f,.25f), V(-.34f,1.03f,.20f),
                                  V(28,25,0)),
                            _ => (V(.31f,1.15f,.08f), V(.23f,1.14f,.30f), V(.30f,1.11f,.14f),
                                  V(-.14f,1.43f,.22f), V(-.38f,1.30f,.32f), V(-.44f,1.18f,.20f),
                                  V(0,40,0))
                        };
                    else if(form.type==ZombieType.Bloater)
                        stroke=style switch
                        {
                            // Clutch the belly, shudder, double over, or throw the arms wide.
                            0 => (V(.23f,1.12f,.27f), V(.18f,1.21f,.34f), V(.35f,1.08f,.25f),
                                  V(-.20f,1.11f,.25f), V(-.18f,1.11f,.32f), V(-.34f,1.07f,.22f),
                                  V(5,5,0)),
                            1 => (V(.38f,1.29f,.14f), V(.47f,1.41f,.28f), V(.46f,1.17f,.20f),
                                  V(-.24f,1.08f,.27f), V(-.27f,1.22f,.31f), V(-.34f,1.10f,.20f),
                                  V(28,12,0)),
                            2 => (V(.29f,1.09f,.34f), V(.31f,.95f,.43f), V(.38f,1.08f,.21f),
                                  V(-.29f,1.10f,.33f), V(-.31f,.98f,.43f), V(-.34f,1.07f,.23f),
                                  V(36,36,0)),
                            _ => (V(.35f,1.04f,.17f), V(.49f,1.48f,.15f), V(.47f,1.17f,.16f),
                                  V(-.31f,1.07f,.15f), V(-.49f,1.44f,.14f), V(-.46f,1.18f,.16f),
                                  V(20,20,0))
                        };
                    else
                    {
                        bool hammer=form.type==ZombieType.Brute;
                        stroke=style switch
                        {
                            // Diagonal claw, opposite backhand, grab/slam, rising rake, and left hook.
                            0 => (V(.43f,1.57f,.04f), V(.05f,1.27f,.48f), V(-.18f,1.12f,.32f),
                                  V(-.32f,1.13f,.09f), V(-.35f,1.25f,.27f), V(-.26f,1.36f,.29f),
                                  V(54,15,0)),
                            1 => (V(.29f,1.19f,.13f), V(.30f,1.31f,.24f), V(.19f,1.39f,.25f),
                                  V(.04f,1.43f,.22f), V(-.12f,1.27f,.50f), V(-.43f,1.14f,.25f),
                                  V(10,64,0)),
                            2 => (V(.34f,hammer?1.75f:1.46f,.10f), V(.17f,hammer?1.09f:1.31f,.48f), V(.11f,hammer?.98f:1.16f,.37f),
                                  V(-.34f,hammer?1.75f:1.46f,.10f), V(-.17f,hammer?1.09f:1.31f,.48f), V(-.11f,hammer?.98f:1.16f,.37f),
                                  V(hammer?51:23,hammer?51:23,0)),
                            3 => (V(.40f,1.01f,.05f), V(.10f,1.39f,.48f), V(-.05f,1.55f,.31f),
                                  V(-.30f,1.38f,.15f), V(-.31f,1.26f,.24f), V(-.32f,1.13f,.18f),
                                  V(-32,17,0)),
                            _ => (V(.24f,1.33f,.20f), V(.26f,1.15f,.23f), V(.35f,1.09f,.18f),
                                  V(-.45f,1.28f,-.09f), V(-.05f,1.15f,.49f), V(.15f,1.08f,.36f),
                                  V(9,48,0))
                        };
                    }
                    right=Arc(right,stroke.windR,stroke.hitR,stroke.carryR);
                    left=Arc(left,stroke.windL,stroke.hitL,stroke.carryL);
                    rolls=Arc(Vector3.zero,stroke.wristRoll*.3f,stroke.wristRoll,stroke.wristRoll*.65f);
                }
                Claw(ru,rf,rh,right,1,rolls.x,form.right,rightRest);
                Claw(lu,lf,lh,left,-1,rolls.y,form.left,leftRest);
            }
            void Posture()
            {
                float lean=form.type switch {ZombieType.Runner=>11,ZombieType.Spitter=>9,ZombieType.Brute=>6,_=>4};
                spine.rotation=Quaternion.Euler(lean,0,-2)*spine.rotation;
                head.rotation=Quaternion.AngleAxis(-lean*.5f,Vector3.right)*head.rotation;
            }
            void EaseLumbarArch()
            {
                // Release excess anterior curvature in the captured guards and
                // strikes. Preserve the ribcage orientation and strike intent.
                var line=Vector3.ProjectOnPlane(rib.position-lumbar.position,Vector3.right).normalized;
                var lower=Vector3.ProjectOnPlane(spine.position-lumbar.position,Vector3.right);
                float bow=Vector3.Dot(lower,Vector3.Cross(Vector3.right,line));
                if(bow<=.024f)return;
                var ribPosition=rib.position;
                var ribRotation=rib.rotation;
                float bend=Mathf.Asin(.024f/lower.magnitude)-Mathf.Asin(Mathf.Clamp(bow/lower.magnitude,-1,1));
                lumbar.rotation=Quaternion.AngleAxis(bend*Mathf.Rad2Deg,Vector3.right)*lumbar.rotation;
                spine.rotation=Quaternion.FromToRotation(rib.position-spine.position,ribPosition-spine.position)*spine.rotation;
                rib.rotation=ribRotation;
            }
            // Measure the silhouette in actor space. Adding pitch to the captured
            // spine compounds its existing flexion, particularly through the neck.
            void CarryTorso(float pitch,float turn,float roll,float gaze,float ear)
            {
                lumbar.localRotation=lumbarRest;spine.localRotation=spineRest;
                rib.localRotation=ribRest;neck.localRotation=neckRest;
                // Align both spans. Rotating the entire S-shaped bind spine
                // at the belt projected the middle of the back past the hips.
                float Inclination(Vector3 axis)=>Mathf.Atan2(axis.z,axis.y)*Mathf.Rad2Deg;
                float lower=pitch+3f-Inclination(spine.position-lumbar.position);
                lumbar.rotation=Quaternion.Euler(lower,turn*.55f,roll*.6f)*lumbar.rotation;
                float upper=pitch-2f-Inclination(neck.position-spine.position);
                spine.rotation=Quaternion.Euler(upper,turn*.45f,roll*.4f)*spine.rotation;
                neck.rotation=Quaternion.Euler(-pitch*.4f,-turn*.45f+gaze*.4f,ear*.4f)*neck.rotation;
                head.rotation=Quaternion.Euler(2f,gaze,ear)*headForward;
            }
            float Hitch(float phase,float start,float peak,float release)
            {
                return Ease(Mathf.InverseLerp(start,peak,phase))*(1-Ease(Mathf.InverseLerp(peak,release,phase)));
            }
            void Shamble(float phase)
            {
                // One arm leads the opposite planted leg. The ankle separation
                // also carries the source motion's actual contact and toe-off.
                float step=Mathf.Clamp((feet[0].position.z-feet[1].position.z)/.23f,-1,1);
                const float effort=.47f;
                bool heavy=form.type==ZombieType.Brute||form.type==ZombieType.Bloater;
                float weak=form.type==ZombieType.Spitter||form.type==ZombieType.Bulwark?-1:1;
                float catchStep=Hitch(phase,.22f,.32f,.62f);
                float search=Hitch(phase,.06f,.14f,.50f);
                CarryTorso((heavy?4:6)+3*catchStep,weak*(4+8*catchStep)-3*step,
                    weak*(2+3*catchStep),weak*(armed?9:20)*search,-weak*(2+5*search));
                // The weak foot skims in swing. Its planted position and the
                // supporting foot's backwards travel still come from the take.
                int leg=weak<0?0:1;
                float clearance=SoleFloors()[leg];
                if(clearance>.006f)
                {
                    float free=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.006f,.07f,clearance));
                    var foot=feet[leg];var orientation=foot.rotation;
                    var goal=foot.position+V(weak*.023f*free,-(clearance-.006f)*.52f*free,-.045f*free);
                    PoseMath.ArmStable(thighs[leg],calves[leg],foot,goal,calves[leg].position+V(weak*.05f,0,.20f));
                    foot.rotation=orientation;
                }

                void Arm(float side,Transform upper,Transform fore,Transform hand,RevenantAsset.Grip grip,Quaternion wrist)
                {
                    float drive=side*step*effort;
                    Vector3 shoulder=upper.position;
                    var elbow=shoulder+V(side*(heavy?.13f:.055f),-.30f,-.22f-.045f*drive);
                    if(armed&&side>0)
                    {
                        var swordHand=shoulder+V(.095f,-.235f+.043f*drive,.165f+.10f*drive);
                        var blade=V(.21f+.07f*drive,.81f-.12f*drive,.51f+.14f*drive);
                        ArmedArm(upper,fore,hand,swordHand,elbow,blade,grip,wrist);
                        return;
                    }
                    if(form.type==ZombieType.Bulwark&&side<0)
                    {
                        var shieldHand=shoulder+V(-.093f,-.19f+.018f*drive,.205f+.045f*drive);
                        ArmedArm(upper,fore,hand,shieldHand,elbow,Vector3.up,grip,wrist,true);
                        return;
                    }
                    bool runner=form.type==ZombieType.Runner;
                    float reach=runner?.24f:heavy?.17f:.21f;
                    float drop=runner?.34f:heavy?.39f:.375f;
                    float lead=runner?.12f:.085f;
                    if(form.type==ZombieType.Walker&&side>0)lead+=.045f;
                    if(form.type==ZombieType.Spitter&&side<0){drop=.30f;reach=.11f;lead=.13f;}
                    var goal=shoulder+V(side*(heavy?.10f:.035f),-drop+.032f*drive,
                        lead+reach*drive);
                    if(side==weak)
                        goal+=V(side*.018f,-.07f+.14f*catchStep,-.09f+.15f*catchStep);
                    else goal+=V(0,.025f,.07f*search);
                    Claw(upper,fore,hand,goal,side,4f+3f*drive+15*catchStep,grip,wrist,elbow);
                }
                Arm(1,ru,rf,rh,form.right,rightRest);
                Arm(-1,lu,lf,lh,form.left,leftRest);
            }
            void ChasePose(RevenantPursuitCapture.Pose pose,float extension)
            {
                bool heavy=form.type==ZombieType.Brute||form.type==ZombieType.Bloater;
                bool shield=form.type==ZombieType.Bulwark;
                float pitch=12f+.62f*pose.pitch+(form.type==ZombieType.Runner?3f:armed?-4f:heavy?-2f:0);
                float turn=Mathf.Clamp(pose.shoulderTurn,-28,28)*.86f;
                CarryTorso(pitch,turn,Mathf.Clamp(pose.bank,-9,9)*.78f,turn*.12f,-pose.bank*.18f);
                // Counter the drive at the neck. The brow travels with the chest,
                // while the face can still acquire the player in LateUpdate.
                head.rotation=Quaternion.AngleAxis(5f+pose.pitch*.12f,Vector3.right)*head.rotation;

                void Arm(int leg,Transform upper,Transform fore,Transform hand,RevenantAsset.Grip grip,Quaternion wrist)
                {
                    float side=leg==0?-1:1;
                    var limb=leg==0?pose.left:pose.right;
                    Vector3 humerus=limb.upperArm.normalized, radius=limb.forearm.normalized;
                    float drive=limb.Drive;
                    var collar=leg==0?leftCollar:rightCollar;
                    collar.rotation=Quaternion.Euler(0,-side*(drive-.4f)*12f,-side*4f*drive)*collar.rotation;
                    var shoulder=upper.position;
                    float upperLength=Vector3.Distance(shoulder,fore.position),lowerLength=Vector3.Distance(fore.position,hand.position);
                    var elbow=shoulder+humerus*upperLength;
                    var target=elbow+radius*lowerLength;
                    if(armed&&side>0)
                    {
                        var guard=shoulder+V(.10f,-.29f+.13f*drive,.055f+.29f*drive);
                        ArmedArm(upper,fore,hand,guard,elbow,V(.18f,.71f-.16f*drive,.68f+.17f*drive),grip,wrist);return;
                    }
                    if(shield&&side<0)
                    {
                        ArmedArm(upper,fore,hand,shoulder+V(-.07f,-.20f+.045f*drive,.25f+.07f*drive),elbow,Vector3.up,grip,wrist,true);
                        return;
                    }
                    // Lead with the elbow through recovery, then uncoil the wrist
                    // into a grasp. The other elbow can travel fully behind the ribs.
                    float cast=pose.Reach(leg)*(.9f+.1f*extension);
                    float length=upperLength+lowerLength;
                    Vector3 snatch=V(side*.08f,heavy?-.19f:-.045f,length*.95f);
                    if(form.type==ZombieType.Spitter&&leg==0)snatch=V(.01f,-.09f,.15f);
                    target+=V(0,-.08f,-.045f)*(1-drive);
                    target=Vector3.Lerp(target,shoulder+snatch,cast);
                    elbow+=V(side*.065f,.035f,.19f)*cast;
                    // A human sprinter crosses the arm towards the sternum. The
                    // broader infected torsos require clearance on the backswing.
                    float outward=(target.x-shoulder.x)*side;
                    target.x=shoulder.x+side*Mathf.Clamp(outward,heavy?.025f:-.07f,.15f);
                    Claw(upper,fore,hand,target,side,Mathf.Lerp(-8,19,cast),grip,wrist,elbow);
                }
                Arm(0,lu,lf,lh,form.left,leftRest);
                Arm(1,ru,rf,rh,form.right,rightRest);
            }
            void Attack(float t,int style)
            {
                float sourceTime=t<impact?.60f*t/impact:.60f+.40f*(t-impact)/.55f;
                capture.Apply("Z_Idle",0,tracked);
                var idleRot=tracked.Select(b=>b.localRotation).ToArray();var idlePos=tracked.Select(b=>b.localPosition).ToArray();
                capture.Apply("Z_Attack",sourceTime,tracked);
                float weight=Ease(t/.11f)*(1-Ease((t-impact-.18f)/.37f));
                for(int i=0;i<tracked.Length;i++)
                {
                    tracked[i].localRotation=Quaternion.Slerp(idleRot[i],tracked[i].localRotation,weight);
                    tracked[i].localPosition=Vector3.Lerp(idlePos[i],tracked[i].localPosition,weight);
                }
                Posture();
                (Vector3 wind,Vector3 contact,Vector3 follow) body=form.type switch
                {
                    ZombieType.Spitter=>style switch
                    {
                        0=>(V(-21,-7,0),V(19,0,1),V(14,2,2)),
                        1=>(V(21,3,0),V(31,0,0),V(20,1,2)),
                        _=>(V(-8,-19,10),V(13,0,-8),V(-7,12,-12))
                    },
                    ZombieType.Bloater=>style switch
                    {
                        0=>(V(6,4,3),V(15,1,1),V(8,4,1)),
                        1=>(V(4,-15,9),V(-10,13,-7),V(11,-8,8)),
                        2=>(V(14,-3,0),V(34,0,2),V(14,1,1)),
                        _=>(V(15,0,0),V(-15,0,0),V(8,0,4))
                    },
                    _=>style switch
                    {
                        0=>(V(-5,23,-5),V(7,-9,3),V(14,-25,9)),
                        1=>(V(7,armed?18:-24,6),V(11,armed?3:10,-1),V(12,armed?2:22,-7)),
                        2=>(V(armed?12:-13,armed?-27:1,3),V(armed?9:17,0,-2),V(armed?-5:24,armed?26:0,-6)),
                        3=>(V(armed?-12:17,9,6),V(armed?11:0,-4,2),V(armed?20:-11,-13,-5)),
                        _=>(V(6,-29,8),V(14,8,-5),V(22,23,-11))
                    }
                };
                var tilt=Flight(Vector3.zero,body.wind,body.contact,body.follow,t,impact,Lead(style,impact));
                pelvis.rotation=Quaternion.Euler(0,tilt.y*.2f,tilt.z*.32f)*pelvis.rotation;
                spine.rotation=Quaternion.Euler(tilt)*spine.rotation;
                head.rotation=Quaternion.Euler(-tilt.x*.4f,-tilt.y*.55f,-tilt.z*.4f)*head.rotation;
                EaseLumbarArch();
                Arms(t,style,true);
                PlantFeet();
            }
            string[] suffixes=armed?new[]{"_Cut","_Thrust","_RisingCut","_Overhead"}
                :form.type==ZombieType.Spitter?new[]{"_Cut","_Thrust","_SideSpit"}
                :form.type==ZombieType.Bloater?new[]{"_Cut","_Thrust","_Grab","_RisingRake"}
                :new[]{"_Cut","_Thrust","_Grab","_RisingRake","_LeftHook"};
            form.attacks=new AnimationClip[suffixes.Length];
            form.blades=armed?new RevenantAsset.BladeTrack[suffixes.Length]:Array.Empty<RevenantAsset.BladeTrack>();
            for(int style=0;style<suffixes.Length;style++)
            {
                int s=style;
                form.attacks[style]=Bake(form.type.ToString(),form.type+suffixes[style],impact+.55f,false,t=>Attack(t,s),armed?s:-1);
            }
            var stats=ZombieTypes.Get(form.type);
            bool heavyRun=form.type==ZombieType.Brute||form.type==ZombieType.Bloater||form.type==ZombieType.Warlord;
            float cycle=form.type==ZombieType.Runner?.62f:heavyRun?.78f:.68f;
            float pursuitSpeed=stats.speed/stats.scale;
            // With an unequal step pair, size the longest plant to the leg.
            // A long support on a fast, short-legged form otherwise forces
            // the whole stride down into a squat near maximum extension.
            float longestPlant=0;
            for(int leg=0;leg<2;leg++)
            {
                var step=RevenantAsset.FootAt(form.type,leg,0);
                longestPlant=Mathf.Max(longestPlant,Mathf.Max(step.support,step.nextSupport));
            }
            cycle=Mathf.Min(cycle,1.12f*legLength/(pursuitSpeed*longestPlant));
            form.compactSpeed=pursuitSpeed*.64f;
            form.runSpeed=pursuitSpeed;
            var locomotion=new AnimationClip[4];
            var goals=new Vector3[2];var ankles=new Quaternion[2];
            var footfalls=new RevenantAsset.Footfall[2];
            for(int gait=0;gait<4;gait++)
            {
                int g=gait;bool sprint=g>=2;
                string motion=g==0?"Z_Idle":
                    form.type==ZombieType.Brute||form.type==ZombieType.Bloater||form.type==ZombieType.Spitter?"Z_Walk1_InPlace":"Z_Walk_InPlace";
                float take=sprint?cycle:capture.Get(motion).length;
                float duration=g==0?take:2*take;
                string suffix=g==0?"_Guard":g==1?"_Walk":g==2?"_CompactRun":"_Run";
                float heightAllowance=0,deepestCompression=0;
                bool fitting=false;
                void Locomotion(float t)
                {
                    if(!sprint)
                    {
                        float local=Mathf.Repeat(t,take);
                        capture.Apply(motion,local,tracked);PlantFeet();
                        if(g==0){Posture();EaseLumbarArch();Arms(0,0,false,Mathf.Sin(t/duration*Mathf.PI*2)*.15f);}
                        else Shamble(local/take);
                        return;
                    }
                    float phase=t/duration;
                    for(int leg=0;leg<2;leg++)footfalls[leg]=RevenantAsset.FootAt(form.type,leg,phase);
                    var pose=sprintCapture.Sample(form.type,footfalls[0],footfalls[1]);
                    float afterRelease=Mathf.Max(0,Mathf.Min(footfalls[0].elapsed-footfalls[0].support,footfalls[1].elapsed-footfalls[1].support));
                    float beforeLanding=Mathf.Min(footfalls[0].period-footfalls[0].elapsed,footfalls[1].period-footfalls[1].elapsed);
                    float transfer=afterRelease/Mathf.Max(.0001f,afterRelease+beforeLanding);
                    float soleClearance=.012f*Mathf.Pow(Mathf.Sin(Mathf.PI*transfer),2);
                    pelvis.rotation=Quaternion.Euler(-2,Mathf.Clamp(pose.hipTurn,-15,15)*.75f,-pose.bank*.25f)*pelvis.rotation;
                    var hip=pelvis.position;
                    hip.y=(heavyRun?.831f:.846f)-heightAllowance+.40f*pose.rise;
                    hip.x+=.014f*Mathf.Clamp(pose.bank/6f,-1,1);
                    hip.z=.018f;
                    pelvis.position=hip;
                    float distance=(g==2?form.compactSpeed:form.runSpeed)*cycle;
                    for(int leg=0;leg<2;leg++)
                    {
                        float stride=footfalls[leg].elapsed,contact=footfalls[leg].support;
                        float stance=Mathf.Clamp01(stride/contact);
                        float swing=footfalls[leg].Swing;
                        // Heel first, a broad sole through load, then roll off the
                        // ball. The trailing heel folds during flight only.
                        var limb=leg==0?pose.left:pose.right;
                        float rollOff=heavyRun?35f:42f;
                        float pitch=-7f*(1-Ease(stance/.21f))+rollOff*Ease((stance-.60f)/.40f);
                        if(stride>contact)
                        {
                            float measured=Mathf.Clamp(limb.footPitch-19f,-17f,113f);
                            pitch=Mathf.Lerp(rollOff,measured,Ease(swing/.32f));
                            pitch=Mathf.Lerp(pitch,-7f,Ease((swing-.79f)/.21f));
                        }
                        ankles[leg]=Quaternion.AngleAxis(solePitch[leg]+pitch,Vector3.right)*standingFeet[leg];
                        feet[leg].rotation=ankles[leg];
                        toes[leg].localRotation=standingToes[leg];
                        float toeFlex=Mathf.Max(0,pitch)*.72f*(1-Ease(swing/.27f));
                        toes[leg].rotation=Quaternion.AngleAxis(-toeFlex,Vector3.right)*toes[leg].rotation;
                    }
                    var floors=SoleFloors();
                    float compression=0;
                    for(int leg=0;leg<2;leg++)
                    {
                        // Both runs share contact phase and cycle time. During stance
                        // the forefoot retreats by exactly the travelled root distance.
                        var step=footfalls[leg];
                        float contact=step.support,stride=step.elapsed,swing=step.Swing;
                        float travel=contact*.5f-stride;
                        if(stride>contact)
                        {
                            // Match ground velocity at both ends of the swing;
                            // taper the follow-through once the ankle releases.
                            float ends=swing*(1-swing);
                            float follow=(step.period-contact)*ends*(1-2*swing)/(1+12*ends);
                            travel=.5f*Mathf.Lerp(-contact,step.nextSupport,Ease(swing))-follow;
                        }
                        var limb=leg==0?pose.left:pose.right;
                        var foot=feet[leg];
                        float toeZ=.13f+distance*travel;
                        // During recovery follow the recorded rearward sweep and
                        // rapid knee drive. At either end match the planted velocity.
                        float free=Ease(swing/.21f)*(1-Ease((swing-.75f)/.25f));
                        float sourceTravel=.08f+limb.ball.z*distance/2.48f;
                        toeZ=Mathf.Lerp(toeZ,sourceTravel,free);
                        float side=leg==0?-1:1;
                        float lane=side*(heavyRun?.14f:.103f);
                        var goal=foot.position;
                        goal.x+=Mathf.Lerp(lane,side*Mathf.Clamp(side*limb.ball.x,.065f,.18f),free)-toes[leg].position.x;
                        goal.z+=toeZ-toes[leg].position.z;
                        float recovery=Mathf.Max(0,limb.ball.y)*(g==2?.78f:1f)*(heavyRun?.85f:1f);
                        goal.y+=recovery*Ease(swing/.15f)*(1-Ease((swing-.72f)/.28f))+soleClearance-floors[leg];
                        goals[leg]=goal;
                        // Compress the pelvis only as far as needed for a reachable
                        // plant. A straightened knee would otherwise drag the foot.
                        float reach=Vector3.Distance(thighs[leg].position,calves[leg].position)+
                            Vector3.Distance(calves[leg].position,foot.position)-.006f;
                        var offset=thighs[leg].position-goal;
                        float vertical=Mathf.Sqrt(Mathf.Max(0,reach*reach-offset.x*offset.x-offset.z*offset.z));
                        compression=Mathf.Max(compression,offset.y-vertical);
                    }
                    if(fitting){deepestCompression=Mathf.Max(deepestCompression,compression);return;}
                    pelvis.position-=Vector3.up*compression;
                    for(int leg=0;leg<2;leg++)
                    {
                        var thigh=leg==0?pose.left.thigh:pose.right.thigh;
                        var knee=thighs[leg].position+V(Mathf.Clamp(thigh.x,-.22f,.22f)*.38f,-.24f,.32f+.17f*thigh.z);
                        PoseMath.ArmStable(thighs[leg],calves[leg],feet[leg],goals[leg],knee);
                        feet[leg].rotation=ankles[leg];
                    }
                    ChasePose(pose,g==3?1:0);
                }
                if(sprint)
                {
                    // Fit one working height to the longest extension in the
                    // whole clip. Solving the available height afresh at each
                    // toe-off makes the head bounce whenever a knee straightens.
                    fitting=true;
                    for(int frame=0;frame<96;frame++){Reset();Locomotion(duration*frame/96f);}
                    fitting=false;heightAllowance=deepestCompression;
                }
                locomotion[g]=Bake(form.type.ToString(),form.type+suffix,duration,true,Locomotion,fingers:sprint?(phase,side)=>
                {
                    if(!RevenantHandShapes.Free(form.type,side))return 0f;
                    var pose=sprintCapture.Sample(form.type,RevenantAsset.FootAt(form.type,0,phase),RevenantAsset.FootAt(form.type,1,phase));
                    return Mathf.Lerp(-.79f,.99f,pose.Reach(side))*(side==0&&form.type==ZombieType.Spitter?.78f:1f);
                }:null);
            }
            form.idlePeriod=locomotion[0].length;form.walkPeriod=locomotion[1].length;form.runPeriod=locomotion[3].length;
            string path=Dir+"/"+form.type+".controller";
            var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if(controller==null)controller=AnimatorController.CreateAnimatorControllerAtPath(path);
            else
            {
                // Preserve the controller's GUID: deleting/recreating it breaks
                // prefab references and any running enemies in another editor.
                var sm=controller.layers[0].stateMachine;
                foreach(var transition in sm.anyStateTransitions)sm.RemoveAnyStateTransition(transition);
                foreach(var state in sm.states)sm.RemoveState(state.state);
                foreach(var tree in AssetDatabase.LoadAllAssetsAtPath(path).OfType<BlendTree>())UnityEngine.Object.DestroyImmediate(tree,true);
                controller.parameters=Array.Empty<AnimatorControllerParameter>();
            }
            foreach(string p in new[]{"Speed","MoveMul","AttackMul","AttackStyle"})controller.AddParameter(p,AnimatorControllerParameterType.Float);
            foreach(string p in new[]{"attack","die"})controller.AddParameter(p,AnimatorControllerParameterType.Trigger);
            foreach(string p in new[]{"dieForward","isMoving"})controller.AddParameter(p,AnimatorControllerParameterType.Bool);
            var parameters=controller.parameters;foreach(var p in parameters)if(p.name=="MoveMul"||p.name=="AttackMul")p.defaultFloat=1;controller.parameters=parameters;
            var machine=controller.layers[0].stateMachine;var loco=machine.AddState("Locomotion");machine.defaultState=loco;
            var blend=new BlendTree{name="Undead locomotion",blendParameter="Speed",useAutomaticThresholds=false};AssetDatabase.AddObjectToAsset(blend,controller);
            blend.AddChild(locomotion[0],0);blend.AddChild(locomotion[1],form.walkSpeed);blend.AddChild(locomotion[2],form.compactSpeed);blend.AddChild(locomotion[3],form.runSpeed);loco.motion=blend;loco.speedParameter="MoveMul";loco.speedParameterActive=true;
            var attack=machine.AddState("Attack");attack.speedParameter="AttackMul";attack.speedParameterActive=true;
            var strikes=new BlendTree{name="Revenant attacks",blendParameter="AttackStyle",useAutomaticThresholds=false};AssetDatabase.AddObjectToAsset(strikes,controller);
            for(int style=0;style<form.attacks.Length;style++)strikes.AddChild(form.attacks[style],style);attack.motion=strikes;
            var start=loco.AddTransition(attack);start.AddCondition(AnimatorConditionMode.If,0,"attack");start.hasExitTime=false;start.hasFixedDuration=true;start.duration=.055f;
            var finish=attack.AddTransition(loco);finish.hasExitTime=true;finish.exitTime=.95f;finish.hasFixedDuration=true;finish.duration=.09f;
            for(int i=0;i<2;i++)
            {
                var dead=machine.AddState(i==1?"Die Forward":"Die Back");dead.motion=deathClips[i];
                var transition=machine.AddAnyStateTransition(dead);transition.AddCondition(AnimatorConditionMode.If,0,"die");transition.AddCondition(i==1?AnimatorConditionMode.If:AnimatorConditionMode.IfNot,0,"dieForward");transition.duration=.12f;transition.canTransitionToSelf=false;
            }
            form.controller=controller;EditorUtility.SetDirty(controller);
        }
        File.WriteAllText("Tools/ArtPipeline/Revenants/actions.json",JsonUtility.ToJson(new ActionExport{actions=actions.ToArray()}));
        RevenantAnimationOptimization.Finish();
        UnityEngine.Object.DestroyImmediate(go);EditorUtility.SetDirty(data);AssetDatabase.SaveAssets();Debug.Log("[Revenants] Baked "+data.forms.Sum(f=>f.attacks.Length)+" attacks, 32 seamless locomotion clips and two deaths on the deformation rig");
    }
}
