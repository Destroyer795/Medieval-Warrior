using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class RevenantReview
{
    [MenuItem("Medieval Warrior/Revenants/Review roster")]
    public static void Run()
    {
        const string output="Artifacts/Revenants/Review";Directory.CreateDirectory(output);
        var report=new StringBuilder();int failures=0;
        void Check(bool ok,string what){report.AppendLine((ok?"PASS ":"FAIL ")+what);if(!ok)failures++;}
        var data=AssetDatabase.LoadAssetAtPath<RevenantAsset>("Assets/Resources/Revenants/Roster.asset");
        Check(data!=null&&data.forms.Length==8,"Eight Blender archetypes imported");
        Check(data.surface.shader.isSupported&&!ShaderUtil.ShaderHasError(data.surface.shader),
            "Revenant surface shader compiles on the review device");
        foreach(string property in new[]{"_MainTex","_NormalAtlas","_SurfaceAtlas","_SkinNormal"})
            Check(data.surface.GetTexture(property)!=null&&data.skinSurfaces.All(m=>m.GetTexture(property)==data.surface.GetTexture(property)),
                "All four skin palettes share "+property);
        Check(data.skinSurfaces.Select(m=>m.GetTexture("_SkinTex")).Where(t=>t!=null).Distinct().Count()==4,
            "Four anatomical albedos are bound to the roster");
        var previous=SceneManager.GetActiveScene();bool replace=string.IsNullOrEmpty(previous.path);
        float shadowDistance=QualitySettings.shadowDistance;int cascades=QualitySettings.shadowCascades;var resolution=QualitySettings.shadowResolution;
        if(replace&&previous.isDirty)throw new InvalidOperationException("Save the untitled scene before opening the roster review");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,replace?NewSceneMode.Single:NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        try
        {
            QualitySettings.shadowDistance=25;QualitySettings.shadowCascades=2;QualitySettings.shadowResolution=UnityEngine.ShadowResolution.VeryHigh;
            RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor=new Color(.42f,.47f,.53f);RenderSettings.ambientEquatorColor=new Color(.26f,.28f,.30f);RenderSettings.ambientGroundColor=new Color(.16f,.15f,.14f);
            RenderSettings.fog=false;
            void Light(string n,Vector3 angles,Color color,float intensity)
            {
                var go=new GameObject(n);go.transform.eulerAngles=angles;var light=go.AddComponent<Light>();light.type=LightType.Directional;light.color=color;light.intensity=intensity;light.shadows=LightShadows.Soft;light.shadowBias=.03f;light.shadowNormalBias=.15f;
            }
            Light("Large warm key",new Vector3(35,-35,0),new Color(1,.88f,.73f),1.15f);
            Light("Cool rim",new Vector3(45,150,0),new Color(.55f,.72f,1),.8f);
            var ground=GameObject.CreatePrimitive(PrimitiveType.Plane);ground.transform.localScale=Vector3.one*3;
            var floor=new Material(Shader.Find("Standard"));floor.color=new Color(.13f,.14f,.15f);floor.SetFloat("_Glossiness",.13f);ground.GetComponent<Renderer>().sharedMaterial=floor;
            var camera=new GameObject("Roster camera").AddComponent<Camera>();camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.065f,.075f,.085f);camera.nearClipPlane=.05f;camera.farClipPlane=100;
            void Capture(string file,Vector3 position,Vector3 focus,float ortho,int width=900,int height=1100)
            {
                camera.transform.SetPositionAndRotation(position,Quaternion.LookRotation(focus-position));camera.orthographic=true;camera.orthographicSize=ortho;
                // Camera.Render in edit mode does not reliably advance GPU skinning.
                // Bake the exact sampled pose for each still, then restore its SMR.
                var baked=new List<(SkinnedMeshRenderer skin,GameObject go,Mesh mesh)>();
                foreach(var skin in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None).Where(s=>s.enabled&&s.gameObject.scene==scene))
                {
                    var mesh=UnityEngine.Object.Instantiate(skin.sharedMesh);
                    var v=mesh.vertices;var n=mesh.normals;var weights=mesh.boneWeights;
                    for(int shape=0;shape<mesh.blendShapeCount;shape++)
                    {
                        float weight=skin.GetBlendShapeWeight(shape)*.01f;
                        if(weight<=0)continue;
                        var dp=new Vector3[v.Length];var dn=new Vector3[v.Length];
                        mesh.GetBlendShapeFrameVertices(shape,0,dp,dn,null);
                        for(int i=0;i<v.Length;i++){v[i]+=dp[i]*weight;n[i]+=dn[i]*weight;}
                    }
                    mesh.ClearBlendShapes();
                    var matrices=skin.bones.Select((b,i)=>b.localToWorldMatrix*mesh.bindposes[i]).ToArray();
                    for(int i=0;i<v.Length;i++)
                    {
                        var w=weights[i];Vector3 p=v[i],normal=n[i];
                        v[i]=matrices[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0+matrices[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1+matrices[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2+matrices[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
                        n[i]=(matrices[w.boneIndex0].MultiplyVector(normal)*w.weight0+matrices[w.boneIndex1].MultiplyVector(normal)*w.weight1+matrices[w.boneIndex2].MultiplyVector(normal)*w.weight2+matrices[w.boneIndex3].MultiplyVector(normal)*w.weight3).normalized;
                    }
                    mesh.vertices=v;mesh.normals=n;mesh.RecalculateBounds();mesh.RecalculateTangents();
                    var go=new GameObject("Review pose");
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterials=skin.sharedMaterials;
                    var block=new MaterialPropertyBlock();skin.GetPropertyBlock(block);renderer.SetPropertyBlock(block);
                    skin.enabled=false;baked.Add((skin,go,mesh));
                }
                var rt=new RenderTexture(width,height,24){antiAliasing=4};camera.targetTexture=rt;camera.Render();var old=RenderTexture.active;RenderTexture.active=rt;
                var tex=new Texture2D(width,height,TextureFormat.RGB24,false);tex.ReadPixels(new Rect(0,0,width,height),0,0);tex.Apply();File.WriteAllBytes(output+"/"+file+".png",tex.EncodeToPNG());
                RenderTexture.active=old;camera.targetTexture=null;UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(tex);
                foreach(var b in baked){b.skin.enabled=true;UnityEngine.Object.DestroyImmediate(b.go);UnityEngine.Object.DestroyImmediate(b.mesh);}
            }
            var actors=new List<GameObject>();
            var lane=new GameObject("Stride reference marks");
            var paint=new Material(floor){color=new Color(.33f,.32f,.29f)};
            for(int mark=0;mark<17;mark++)
            {
                var line=GameObject.CreatePrimitive(PrimitiveType.Quad);
                line.transform.SetParent(lane.transform,false);
                line.transform.localRotation=Quaternion.Euler(90,0,0);
                line.transform.localScale=new Vector3(3,.024f,1);
                line.GetComponent<Renderer>().sharedMaterial=paint;
            }
            lane.SetActive(false);
            foreach(var form in data.forms)
            {
                UnityEngine.Random.InitState(17+(int)form.type);
                var actor=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(RevenantBuilder.Source));actor.name=form.type.ToString();actor.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);actor.transform.localScale=Vector3.one;
                var visual=RevenantVisual.Install(actor,form.type);var animator=actor.GetComponent<Animator>();animator.enabled=false;
                var mesh=form.mesh;
                Check(mesh.vertexCount>10000&&mesh.triangles.Length/3<65000,form.type+": continuous anatomy within crowd triangle budget");
                Check(mesh.subMeshCount==1&&data.skinSurfaces.Contains(visual.Body.sharedMaterial),form.type+": one shared matte body draw");
                Check(form.hair!=null&&form.hair.Length==3&&form.hair.All(h=>h!=null&&h.vertexCount>200),form.type+": three fitted hair/beard options");
                Check(data.skinSurfaces.Length==4&&data.skinSurfaces.All(m=>m.GetTexture("_SkinTex")!=null&&m.GetTexture("_SkinTex").width==2048),form.type+": four detailed anatomical UV skin maps");
                Check(mesh.boneWeights.All(w=>Mathf.Abs(w.weight0+w.weight1+w.weight2+w.weight3-1)<.001f),form.type+": normalized four-influence skin");
                Check(form.lod1!=null&&form.lod2!=null&&form.lod1.triangles.Length<mesh.triangles.Length*.55f&&form.lod2.triangles.Length<mesh.triangles.Length*.25f,form.type+": two reduced distance meshes preserve crowd performance");
                Check(actor.GetComponentsInChildren<Renderer>().Count(r=>r.enabled)<=3,form.type+": one body draw and at most two rigid equipment draws; helmet excludes scalp hair");
                bool armed=RevenantVisual.Armed(form.type);
                int attacks=armed||form.type==ZombieType.Bloater?4:form.type==ZombieType.Spitter?3:5;
                Check(form.attacks.Length==attacks&&form.controller!=null,form.type+": "+attacks+" distinct baked combat clips and controller");
                Check(form.helmets!=null&&form.helmets.Length==3&&form.helmets.All(m=>m!=null&&m.vertexCount>400),form.type+": three fitted interchangeable helmet silhouettes");
                if(RevenantVisual.Armed(form.type))Check(form.swords!=null&&form.swords.Length==3&&form.swords.All(m=>m!=null&&m.vertexCount>400),form.type+": three palm-mounted sword variants");
                Check(mesh.uv2.Any(uv=>Mathf.Abs(uv.x-12)<.1f),form.type+": trousers have their own color channel");
                foreach(var level in new[]{form.mesh,form.lod1,form.lod2})
                {
                    var tiles=level.uv2;var bind=level.vertices;
                    var triangles=level.triangles;
                    bool dressedLegs=form.type==ZombieType.Walker||form.type==ZombieType.Runner;
                    if(dressedLegs)
                    {
                        bool enclosed=true;
                        for(int i=0;i<triangles.Length&&enclosed;i+=3)
                        {
                            int a=triangles[i],b=triangles[i+1],c=triangles[i+2];
                            enclosed=tiles[a].x!=0||Mathf.Max(bind[a].y,Mathf.Max(bind[b].y,bind[c].y))>=.755f;
                        }
                        Check(enclosed,level.name+": hose and turnshoes cover the lower-leg skin");
                    }
                    if(RevenantVisual.Armed(form.type)||form.type==ZombieType.Brute)
                        Check(tiles.Any(t=>t.x==16),level.name+": fitted mail standard survives at this distance");
                }
                Check(mesh.uv2.Count(uv=>Mathf.Abs(uv.x-4)<.1f)>100,form.type+": open mouth includes modeled enamel teeth");
                Check(form.attacks.All(c=>Mathf.Abs(c.length-(ZombieTypes.Get(form.type).windup+.55f))<.02f),form.type+": clip contact/recovery timing matches brain");
                var idle=form.controller.animationClips.First(c=>c.name.EndsWith("_Guard")||c.name=="Z_Idle");idle.SampleAnimation(actor,0);
                Capture(form.type+"-front",new Vector3(2.1f,1.55f,4.5f),new Vector3(0,.91f,0),1.11f);
                Capture(form.type+"-side",new Vector3(4.5f,1.45f,.05f),new Vector3(0,.91f,0),1.11f);
                Capture(form.type+"-back",new Vector3(-1.6f,1.5f,-4.5f),new Vector3(0,.91f,0),1.11f);
                Capture(form.type+"-head",new Vector3(.37f,1.72f,1.25f),new Vector3(0,1.63f,.02f),.24f,800,800);
                if(form.type==ZombieType.Walker)
                {
                    foreach(var oldHair in actor.GetComponentsInChildren<MeshRenderer>().Where(r=>r.name=="Matted hair and beard"))oldHair.enabled=false;
                    var hairObject=new GameObject("Hair option review");hairObject.transform.SetParent(visual.Body.bones.First(b=>b.name=="Base HumanHead"),false);
                    var filter=hairObject.AddComponent<MeshFilter>();hairObject.AddComponent<MeshRenderer>().sharedMaterial=data.hairSurface;
                    for(int option=0;option<3;option++)
                    {
                        filter.sharedMesh=form.hair[option];Capture("Walker-hair-"+option,new Vector3(.37f,1.78f,1.25f),new Vector3(0,1.68f,.02f),.25f,800,800);
                        Capture("Walker-hair-"+option+"-side",new Vector3(1.25f,1.76f,.08f),new Vector3(0,1.67f,.02f),.25f,800,800);
                    }
                    Check(form.hair.All(h=>h.uv2.Any(uv=>uv.x==9)&&h.uv2.Any(uv=>uv.x==8)),"Hair meshes retain separate strand and scalp surface coordinates");
                    UnityEngine.Object.DestroyImmediate(hairObject);
                }
                var hand=visual.SwordHand.position;
                Capture(form.type+"-hand",hand+new Vector3(.4f,.12f,.65f),hand+new Vector3(0,-.015f,.025f),.22f,800,800);
                foreach(bool left in new[]{false,true})
                {
                    var wrist=left?visual.ShieldHand:visual.SwordHand;var frame=left?form.left:form.right;
                    string side=left?"L":"R";var index=visual.Body.bones.First(b=>b.name=="Base Human"+side+"ArmDigit21");var pinky=visual.Body.bones.First(b=>b.name=="Base Human"+side+"ArmDigit51");
                    Check(Vector3.Dot(wrist.TransformDirection(frame.along).normalized,(index.position-pinky.position).normalized)>.94f,
                        form.type+": "+side+" thumb-side axis agrees with the actual finger bones");
                    float chirality=Vector3.Dot(Vector3.Cross(frame.along,frame.distal),frame.dorsal);
                    Check(chirality*(left?-1:1)>.99f,form.type+": "+side+" correct palm handedness");
                    if(form.type==ZombieType.Walker)
                    {
                        Vector3 dorsal=wrist.TransformDirection(frame.dorsal).normalized;Vector3 center=wrist.TransformPoint(frame.position);
                        Check(Vector3.Dot(dorsal,left?Vector3.left:Vector3.right)>.5f,
                            "Walker: "+side+" relaxed guard with palm turned inward");
                        Capture("Walker-"+side+"-palm",center-dorsal*.24f+Vector3.forward*.55f+Vector3.up*.13f,center,.16f,800,800);
                    }
                }
                var walk=form.controller.animationClips.First(c=>c.name.EndsWith("_Walk"));
                var lowSpine=visual.Body.bones.First(b=>b.name=="Base HumanSpine1");
                var midSpine=visual.Body.bones.First(b=>b.name=="Base HumanSpine2");
                var neck=visual.Body.bones.First(b=>b.name=="Base HumanNeck");
                var rib=visual.Body.bones.First(b=>b.name=="Base HumanRibcage");
                var crown=visual.Body.bones.First(b=>b.name=="Base HumanHead");
                float lumbarBow=0;
                foreach(var action in form.controller.animationClips.Where(c=>c.name.StartsWith(form.type+"_")))
                for(int sample=0;sample<48;sample++)
                {
                    action.SampleAnimation(actor,action.length*sample/47f);
                    var axis=actor.transform.InverseTransformVector(rib.position-lowSpine.position);
                    var middle=actor.transform.InverseTransformVector(midSpine.position-lowSpine.position);
                    lumbarBow=Mathf.Max(lumbarBow,Vector3.Dot(middle,Vector3.Cross(Vector3.right,axis).normalized));
                }
                Check(lumbarBow<.033f,$"{form.type}: lumbar spine stays within {lumbarBow*100:F1} cm forward of the pelvis-to-ribs line across living poses");
                float maxTrunk=0,maxUpper=0;
                void MeasurePosture()
                {
                    var trunk=actor.transform.InverseTransformDirection(neck.position-lowSpine.position);
                    var upper=actor.transform.InverseTransformDirection(crown.position-rib.position);
                    maxTrunk=Mathf.Max(maxTrunk,Mathf.Atan2(trunk.z,trunk.y)*Mathf.Rad2Deg);
                    maxUpper=Mathf.Max(maxUpper,Mathf.Atan2(upper.z,upper.y)*Mathf.Rad2Deg);
                }
                float worstFloor=0;var vertices=mesh.vertices;var weights=mesh.boneWeights;
                var sole=Enumerable.Range(0,vertices.Length).Where(i=>vertices[i].y<.11f&&(data.bones[weights[i].boneIndex0].Contains("Foot")||data.bones[weights[i].boneIndex0].EndsWith("Digit11"))).ToArray();
                float Lowest(int[] pad,Matrix4x4[] matrices)
                {
                    float y=float.PositiveInfinity;
                    foreach(int i in pad)
                    {
                        var p=vertices[i];var w=weights[i];
                        var q=matrices[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0+matrices[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1+matrices[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2+matrices[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
                        y=Mathf.Min(y,q.y);
                    }
                    return y;
                }
                for(int frame=0;frame<16;frame++)
                {
                    walk.SampleAnimation(actor,walk.length*frame/16);
                    MeasurePosture();
                    var matrices=visual.Body.bones.Select((b,i)=>b.localToWorldMatrix*mesh.bindposes[i]).ToArray();
                    float floorY=Lowest(sole,matrices);
                    worstFloor=Mathf.Max(worstFloor,Mathf.Abs(floorY));
                    if(frame%4==0&&(form.type==ZombieType.Walker||form.type==ZombieType.Swordsman))
                        Capture(form.type+"-walk-"+frame,new Vector3(2.1f,1.55f,4.5f),new Vector3(0,.91f,0),1.11f);
                }
                Check(worstFloor<.015f,form.type+": walking soles remain on the authored floor (max "+worstFloor.ToString("F4")+"m)");
                if(form.type==ZombieType.Walker||form.type==ZombieType.Spitter||form.type==ZombieType.Brute)
                {
                    for(int frame=0;frame<48;frame++)
                    {
                        walk.SampleAnimation(actor,walk.length*frame/48);
                        var travel=Vector3.forward*(form.walkSpeed*walk.length*frame/48);
                        actor.transform.position=travel;lane.SetActive(true);
                        Capture(form.type+"-shamble-"+frame.ToString("D2"),travel+new Vector3(2.7f,1.32f,3.4f),
                            travel+new Vector3(0,.89f,.07f),1.06f,440,520);
                        actor.transform.position=Vector3.zero;lane.SetActive(false);
                    }
                }
                var run=form.controller.animationClips.First(c=>c.name.EndsWith("_Run"));
                var leftFoot=visual.Body.bones.First(b=>b.name=="Base HumanLLegFoot");
                var rightFoot=visual.Body.bones.First(b=>b.name=="Base HumanRFoot");
                var shoulder=visual.Body.bones.First(b=>b.name=="Base HumanRArmUpperarm");
                float forward=0,back=0,farthest=-1,nearest=1,maxRunBend=0,peakOpenReach=0;
                const int pursuitFrames=48;
                for(int frame=0;frame<pursuitFrames;frame++)
                {
                    run.SampleAnimation(actor,run.length*frame/pursuitFrames);
                    MeasurePosture();
                    float step=leftFoot.position.z-rightFoot.position.z;
                    float swing=visual.SwordHand.position.z-shoulder.position.z;
                    if(!armed&&visual.Body.GetBlendShapeWeight(mesh.GetBlendShapeIndex("OpenR"))>65)
                        peakOpenReach=Mathf.Max(peakOpenReach,swing);
                    if(step>farthest){farthest=step;forward=swing;}
                    if(step<nearest){nearest=step;back=swing;}
                    foreach(bool left in new[]{false,true})
                    {
                        var palm=left?visual.ShieldHand:visual.SwordHand;
                        var grip=left?form.left:form.right;
                        maxRunBend=Mathf.Max(maxRunBend,Vector3.Angle(palm.TransformDirection(grip.distal),palm.position-palm.parent.position));
                    }
                    if(form.type==ZombieType.Walker||form.type==ZombieType.Runner||form.type==ZombieType.Brute||form.type==ZombieType.Bulwark)
                    {
                        float stride=form.runSpeed*run.length;
                        if(frame==0)
                            for(int mark=0;mark<lane.transform.childCount;mark++)
                                lane.transform.GetChild(mark).localPosition=new Vector3(0,.003f,(mark-6)*stride/8);
                        var travel=Vector3.forward*(stride*frame/pursuitFrames);
                        actor.transform.position=travel;lane.SetActive(true);
                        var view=form.type==ZombieType.Walker?new Vector3(.75f,1.43f,4.5f):new Vector3(3.3f,1.35f,2.8f);
                        Capture(form.type+"-run-"+frame.ToString("D2"),travel+view,travel+new Vector3(0,.86f,.10f),1.04f,440,520);
                        actor.transform.position=Vector3.zero;lane.SetActive(false);
                    }
                }
                Check(farthest-nearest>form.runSpeed*run.length*.25f&&forward-back>.12f,
                    $"{form.type}: feet separate by {farthest-nearest:F2} m across the stride and the opposite hand advances {forward-back:F2} m");
                if(!armed)Check(peakOpenReach>.38f,$"{form.type}: the open hand reaches {peakOpenReach:F2} m forward of the shoulder in full pursuit");
                Check(maxRunBend<56f,form.type+": running wrists stay within their anatomical bend limit");
                var compact=form.controller.animationClips.First(c=>c.name.EndsWith("_CompactRun"));
                foreach(var clip in new[]{compact,run})
                {
                    float minHead=float.PositiveInfinity,maxHead=float.NegativeInfinity,maxAir=0;
                    float minHip=float.PositiveInfinity,maxHip=float.NegativeInfinity;
                    var recoveries=new float[2];
                    float peakFootSpeed=0;
                    var previousFootRotation=new Quaternion[2];
                    var hip=visual.Body.bones.First(b=>b.name=="Base HumanPelvis");
                    for(int frame=0;frame<96;frame++)
                    {
                        clip.SampleAnimation(actor,clip.length*frame/96);
                        minHead=Mathf.Min(minHead,crown.position.y);maxHead=Mathf.Max(maxHead,crown.position.y);
                        minHip=Mathf.Min(minHip,hip.position.y);maxHip=Mathf.Max(maxHip,hip.position.y);
                        var skin=visual.Body.bones.Select((b,i)=>b.localToWorldMatrix*mesh.bindposes[i]).ToArray();
                        maxAir=Mathf.Max(maxAir,Lowest(sole,skin));
                        recoveries[0]=Mathf.Max(recoveries[0],leftFoot.position.y);
                        recoveries[1]=Mathf.Max(recoveries[1],rightFoot.position.y);
                        for(int side=0;side<2;side++)
                        {
                            var rotation=side==0?leftFoot.rotation:rightFoot.rotation;
                            if(frame>0)peakFootSpeed=Mathf.Max(peakFootSpeed,Quaternion.Angle(previousFootRotation[side],rotation)*96/clip.length);
                            previousFootRotation[side]=rotation;
                        }
                    }
                    Check(maxHead-minHead<.11f&&maxHip-minHip<.072f,
                        $"{clip.name}: head travels {(maxHead-minHead)*100:F1} cm vertically, pelvis {(maxHip-minHip)*100:F1} cm");
                    Check(minHip>.71f,$"{clip.name}: lowest pelvis is {minHip:F2} m on the unscaled rig");
                    Check(maxAir>.006f&&maxAir<.095f,$"{clip.name}: peak clearance under both soles {maxAir*100:F1} cm");
                    Check(Mathf.Min(recoveries[0],recoveries[1])>(clip==run?.31f:.26f),
                        $"{clip.name}: left and right ankles recover to {recoveries[0]:F2} / {recoveries[1]:F2} m");
                    Check(peakFootSpeed<1420,$"{clip.name}: peak foot angular speed at push-off and recovery is {peakFootSpeed:F0} degrees/s");
                    float difference=0;
                    for(int beat=0;beat<12;beat++)
                    {
                        float t=clip.length*beat/24f;
                        clip.SampleAnimation(actor,t);
                        var left=visual.ShieldHand.position-rib.position;var right=visual.SwordHand.position-rib.position;
                        clip.SampleAnimation(actor,t+clip.length*.5f);
                        difference=Mathf.Max(difference,Mathf.Max((visual.ShieldHand.position-rib.position-left).magnitude,
                            (visual.SwordHand.position-rib.position-right).magnitude));
                    }
                    Check(difference>.04f,$"{clip.name}: hand position relative to chest differs by {difference*100:F1} cm between successive strides");
                    for(int side=0;side<2;side++)
                    {
                        if(!RevenantHandShapes.Free(form.type,side))continue;
                        float excursion=0;
                        foreach(bool open in new[]{true,false})
                        {
                            int shape=mesh.GetBlendShapeIndex(RevenantHandShapes.Name(side,open));
                            var dp=new Vector3[mesh.vertexCount];mesh.GetBlendShapeFrameVertices(shape,0,dp,null,null);
                            float peak=0;
                            for(int f=0;f<24;f++)
                            {
                                clip.SampleAnimation(actor,clip.length*f/24);
                                peak=Mathf.Max(peak,visual.Body.GetBlendShapeWeight(shape));
                            }
                            excursion+=dp.Max(d=>d.magnitude)*peak*.01f;
                        }
                        Check(excursion>.035f,$"{clip.name} hand {side}: sampled extension and flexion total {excursion*100:F1} cm");
                    }
                }
                float loadedError=0,leastPushOff=float.PositiveInfinity;
                for(int leg=0;leg<2;leg++)
                {
                    var pads=sole.Where(i=>(vertices[i].x<0)==(leg==0)).ToArray();
                    float backZ=pads.Min(i=>vertices[i].z),span=pads.Max(i=>vertices[i].z)-backZ;
                    var heel=pads.Where(i=>vertices[i].z<backZ+.28f*span).ToArray();
                    var ball=pads.Where(i=>vertices[i].z>backZ+.65f*span).ToArray();
                    for(int stride=0;stride<2;stride++)
                    {
                        float contact=RevenantAsset.ContactAt(form.type,leg,stride);
                        float support=RevenantAsset.FootAt(form.type,leg,(contact+.001f)*.5f).support;
                        foreach(var clip in new[]{compact,run})
                        foreach(float load in new[]{.25f,.45f,.65f,.97f})
                        {
                            clip.SampleAnimation(actor,Mathf.Repeat((contact+load*support)*.5f,1)*clip.length);
                            var skin=visual.Body.bones.Select((b,i)=>b.localToWorldMatrix*mesh.bindposes[i]).ToArray();
                            float rear=Lowest(heel,skin),front=Lowest(ball,skin);
                            if(load<.9f)loadedError=Mathf.Max(loadedError,Mathf.Max(Mathf.Abs(rear),Mathf.Abs(front)));
                            else leastPushOff=Mathf.Min(leastPushOff,rear-front);
                        }
                    }
                }
                Check(loadedError<.018f&&leastPushOff>.018f,$"{form.type}: heel and ball land within {loadedError*100:F1} cm of the floor under load, heel rises {leastPushOff*100:F1} cm at push-off");
                for(int frame=0;frame<24;frame++){compact.SampleAnimation(actor,compact.length*frame/24);MeasurePosture();}
                Check(maxTrunk>18f&&maxTrunk<38f&&maxUpper<maxTrunk+22f,
                    $"{form.type}: spine drives forward below the shoulders (trunk {maxTrunk:F1}, upper {maxUpper:F1} degrees)");
                float loopAngle=0,loopPosition=0;
                foreach(var clip in form.controller.animationClips.Where(c=>c.name.EndsWith("_Guard")||c.name.EndsWith("_Walk")||c.name.EndsWith("_Run")||c.name.EndsWith("_CompactRun")))
                {
                    clip.SampleAnimation(actor,0);var rotation=visual.Body.bones.Select(b=>b.localRotation).ToArray();var position=visual.Body.bones.Select(b=>b.localPosition).ToArray();
                    clip.SampleAnimation(actor,clip.length);
                    for(int b=0;b<visual.Body.bones.Length;b++)
                    {
                        loopAngle=Mathf.Max(loopAngle,Quaternion.Angle(rotation[b],visual.Body.bones[b].localRotation));
                        loopPosition=Mathf.Max(loopPosition,Vector3.Distance(position[b],visual.Body.bones[b].localPosition));
                    }
                }
                Check(loopAngle<.1f&&loopPosition<.0001f,form.type+": idle, walk and run close without a loop seam");
                if(form.type==ZombieType.Walker||form.type==ZombieType.Swordsman)
                {
                    var death=form.controller.animationClips.First(c=>c.name=="Revenant_DeathBack");
                    for(int frame=1;frame<=3;frame++)
                    {
                        death.SampleAnimation(actor,death.length*frame/3);
                        Capture(form.type+"-death-"+frame,new Vector3(2.6f,2.1f,4.5f),new Vector3(0,.65f,-.3f),1.3f);
                    }
                }
                var contacts=new List<Vector3>();
                float wristBend=0,poseStep=0;
                for(int style=0;style<form.attacks.Length;style++)
                {
                    form.attacks[style].SampleAnimation(actor,ZombieTypes.Get(form.type).windup);
                    contacts.Add(visual.SwordHand.position+visual.ShieldHand.position*.37f);
                    var baked=new Mesh();visual.Body.BakeMesh(baked);
                    Check(baked.vertices.All(v=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z))&&baked.bounds.size.magnitude<5,form.type+": finite posed mesh, strike "+style);
                    if(armed)
                    {
                        float scale=ZombieTypes.Get(form.type).scale;
                        Vector3 target=new Vector3(0,1.1f/scale,ZombieTypes.Get(form.type).attackRange*.9f/scale);float miss=float.PositiveInfinity;
                        for(int sample=0;sample<=8;sample++)
                        {
                            form.blades[style].Sample(ZombieTypes.Get(form.type).windup+.015f*sample,out var a,out var b);var d=b-a;
                            float t=Mathf.Clamp01(Vector3.Dot(target-a,d)/d.sqrMagnitude);miss=Mathf.Min(miss,Vector3.Distance(a+d*t,target));
                        }
                        Check(miss*scale<.64f,form.type+": blade passes through melee contact corridor at gameplay scale, strike "+style+" ("+(miss*scale).ToString("F3")+"m)");
                    }
                    UnityEngine.Object.DestroyImmediate(baked);
                    Capture(form.type+"-strike-"+style,new Vector3(2.4f,1.75f,4.5f),new Vector3(0,1,.18f),1.2f);
                    var tracked=visual.Body.bones.Where(b=>b.name.Contains("ArmForearm")||b.name.Contains("ArmUpperarm")||b.name.EndsWith("ArmPalm")).ToArray();
                    Quaternion[] last=null;
                    int frames=Mathf.CeilToInt(form.attacks[style].length*120);
                    for(int frame=0;frame<=frames;frame++)
                    {
                        form.attacks[style].SampleAnimation(actor,form.attacks[style].length*frame/frames);
                        var rotations=tracked.Select(b=>b.rotation).ToArray();
                        if(last!=null)for(int b=0;b<tracked.Length;b++)poseStep=Mathf.Max(poseStep,Quaternion.Angle(last[b],rotations[b]));
                        last=rotations;
                        foreach(bool left in new[]{false,true})
                        {
                            var joint=left?visual.ShieldHand:visual.SwordHand;var fore=joint.parent;var grip=left?form.left:form.right;
                            wristBend=Mathf.Max(wristBend,Vector3.Angle(joint.TransformDirection(grip.distal),joint.position-fore.position));
                        }
                    }
                }
                Check(wristBend<56,form.type+": wrists remain anatomically limited across every attack (max "+wristBend.ToString("F1")+" degrees)");
                Check(poseStep<45,form.type+": no arm flips between 120Hz pose samples (max "+poseStep.ToString("F1")+" degrees)");
                if(!armed)Check(contacts.SelectMany((a,i)=>contacts.Skip(i+1).Select(b=>Vector3.Distance(a,b))).Min()>.025f,
                    form.type+": every attack has a distinct bilateral contact pose");
                idle.SampleAnimation(actor,0);
                if(form.type==ZombieType.Swordsman)
                {
                    var helmet=actor.GetComponentsInChildren<MeshRenderer>().First(r=>r.name=="Fitted interchangeable helmet");
                    var sword=actor.GetComponentsInChildren<MeshRenderer>().First(r=>r.name=="Palm mounted interchangeable sword");
                    var helmetMesh=helmet.GetComponent<MeshFilter>().sharedMesh;var swordMesh=sword.GetComponent<MeshFilter>().sharedMesh;bool shown=helmet.enabled;
                    foreach(var groom in actor.GetComponentsInChildren<MeshRenderer>().Where(r=>r.name=="Matted hair and beard"))groom.enabled=false;
                    for(int option=0;option<3;option++)
                    {
                        helmet.enabled=true;helmet.GetComponent<MeshFilter>().sharedMesh=form.helmets[option];sword.GetComponent<MeshFilter>().sharedMesh=form.swords[option];
                        Capture("Swordsman-equipment-"+option,new Vector3(2.1f,1.55f,4.5f),new Vector3(0,.91f,0),1.11f);
                    }
                    helmet.GetComponent<MeshFilter>().sharedMesh=helmetMesh;sword.GetComponent<MeshFilter>().sharedMesh=swordMesh;helmet.enabled=shown;
                }
                if(form.type==ZombieType.Walker)
                {
                    var original=new MaterialPropertyBlock();visual.Body.GetPropertyBlock(original);
                    var forearm=visual.Body.bones.First(b=>b.name=="Base HumanLArmForearm");
                    Vector3 contact=Vector3.Lerp(forearm.position,visual.ShieldHand.position,.5f)+Vector3.forward*.07f;
                    visual.Injuries.AddHit(contact,Vector3.back);Vector3 focus=visual.Injuries.LastBloodPoint;
                    Capture("Walker-fresh-blood",focus+new Vector3(-.25f,.12f,.6f),focus,.18f,800,800);
                    visual.Body.SetPropertyBlock(original);
                }
                actor.SetActive(false);actors.Add(actor);
            }
            for(int i=0;i<actors.Count;i++)
            {
                actors[i].SetActive(true);actors[i].transform.position=new Vector3((i-3.5f)*1.5f,0,0);actors[i].transform.localScale=Vector3.one*ZombieTypes.Get((ZombieType)i).scale;
            }
            Capture("roster",new Vector3(0,3.2f,16),new Vector3(0,1.8f,0),2.35f,2400,900);
            foreach(var actor in actors)actor.SetActive(false);
            var palettes=new HashSet<int>();
            var apronOptions=new HashSet<float>();var hoodOptions=new HashSet<float>();
            var dressBlock=new MaterialPropertyBlock();
            for(int i=0;i<8;i++)
            {
                UnityEngine.Random.InitState(55+i*107);
                var actor=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(RevenantBuilder.Source));actor.transform.position=Vector3.right*(i-3.5f)*.83f;
                var visual=RevenantVisual.Install(actor,ZombieType.Walker);actor.GetComponent<Animator>().enabled=false;
                visual.Body.GetPropertyBlock(dressBlock);
                apronOptions.Add(dressBlock.GetFloat("_WearApron"));hoodOptions.Add(dressBlock.GetFloat("_WearHood"));
                visual.Form.controller.animationClips.First(c=>c.name.EndsWith("_Guard")).SampleAnimation(actor,0);palettes.Add(visual.OutfitPalette);
            }
            Check(palettes.Count>=4,"Spawned crowd retains independently colored, varied historical dye combinations");
            Check(apronOptions.Count==2&&hoodOptions.Count==2,"Civilian spawns vary the cut of the outfit independently of dye");
            foreach(var civilian in data.forms.Where(f=>f.type==ZombieType.Walker||f.type==ZombieType.Runner))
                foreach(var mesh in new[]{civilian.mesh,civilian.lod1,civilian.lod2})
                    Check(mesh.uv2.Any(uv=>uv.x==14)&&mesh.uv2.Any(uv=>uv.x==15),
                        civilian.type+" apron and hood survive at "+mesh.name);
            Capture("outfit-variety",new Vector3(0,2.2f,12),new Vector3(0,.98f,0),1.38f,2400,900);
            UnityEngine.Object.DestroyImmediate(floor);
            UnityEngine.Object.DestroyImmediate(paint);UnityEngine.Object.DestroyImmediate(lane);
        }
        finally
        {
            QualitySettings.shadowDistance=shadowDistance;QualitySettings.shadowCascades=cascades;QualitySettings.shadowResolution=resolution;
            if(replace)EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            else{SceneManager.SetActiveScene(previous);EditorSceneManager.CloseScene(scene,true);}
        }
        report.AppendLine("Failures: "+failures);File.WriteAllText(output+"/report.txt",report.ToString());Debug.Log("[Revenants] Review complete: "+failures+" failures");
        if(failures>0)throw new InvalidOperationException("Revenant authoring review failed; see "+output+"/report.txt");
    }
}
