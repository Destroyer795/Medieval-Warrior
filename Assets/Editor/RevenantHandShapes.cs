using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Project the anatomical Blender sculpts onto the existing UV-split and
// decimated meshes. Only bare fingers receive a delta. Weapon grips stay rigid.
public static class RevenantHandShapes
{
    [Serializable] class Sample { public Vector3 p, opened, hooked; }
    [Serializable] class Side { public Sample[] samples; }
    [Serializable] class Library { public Side[] sides; }

    public static bool Free(ZombieType type,int side) =>
        type!=ZombieType.Bulwark && (side==0 || (type!=ZombieType.Swordsman && type!=ZombieType.Warlord));

    public static string Name(int side,bool open) => (open?"Open":"Hook")+(side==0?"L":"R");

    public static void Build(RevenantAsset data)
    {
        var library=JsonUtility.FromJson<Library>(File.ReadAllText("Tools/ArtPipeline/Revenants/hand-poses.json"));
        foreach(var form in data.forms)
        foreach(var mesh in new[]{form.mesh,form.lod1,form.lod2})
        {
            if(form.type==ZombieType.Bulwark)continue;
            for(int shape=0;shape<mesh.blendShapeCount;shape++)
                if(!new[]{"OpenL","HookL","OpenR","HookR"}.Contains(mesh.GetBlendShapeName(shape)))
                    throw new InvalidOperationException("Unexpected shape on "+mesh.name);
            mesh.ClearBlendShapes();
            var positions=mesh.vertices;
            var skin=mesh.boneWeights;
            var surfaces=mesh.uv2;
            var triangles=mesh.triangles;
            var restNormals=Normals(positions,triangles);
            for(int side=0;side<2;side++)
            {
                if(!Free(form.type,side))continue;
                int palm=Array.IndexOf(data.bones,"Base Human"+(side==0?"L":"R")+"ArmPalm");
                var opened=new Vector3[positions.Length];
                var hooked=new Vector3[positions.Length];
                for(int i=0;i<positions.Length;i++)
                {
                    if(skin[i].boneIndex0!=palm || surfaces[i].x!=0)continue;
                    // Exact matches for the original sculpture. On a collapsed
                    // LOD edge inverse-distance blend the three nearest samples.
                    Sample a=null,b=null,c=null;
                    float da=float.PositiveInfinity, db=da, dc=da;
                    foreach(var sample in library.sides[side].samples)
                    {
                        float d=(sample.p-positions[i]).sqrMagnitude;
                        if(d<da){c=b;dc=db;b=a;db=da;a=sample;da=d;}
                        else if(d<db){c=b;dc=db;b=sample;db=d;}
                        else if(d<dc){c=sample;dc=d;}
                    }
                    if(da>.0001f)continue;
                    float wa=1/Mathf.Max(da,1e-12f),wb=1/Mathf.Max(db,1e-12f),wc=1/Mathf.Max(dc,1e-12f);
                    opened[i]=(a.opened*wa+b.opened*wb+c.opened*wc)/(wa+wb+wc);
                    hooked[i]=(a.hooked*wa+b.hooked*wb+c.hooked*wc)/(wa+wb+wc);
                }
                void Add(Vector3[] delta,bool open)
                {
                    if(delta.Max(v=>v.magnitude)<.02f)throw new InvalidOperationException("No finger travel on "+mesh.name);
                    var normals=Normals(positions.Select((p,i)=>p+delta[i]).ToArray(),triangles);
                    for(int i=0;i<normals.Length;i++)normals[i]-=restNormals[i];
                    mesh.AddBlendShapeFrame(Name(side,open),100,delta,normals,null);
                }
                Add(opened,true);
                Add(hooked,false);
            }
            EditorUtility.SetDirty(mesh);
        }
    }

    static Vector3[] Normals(Vector3[] vertices,int[] indices)
    {
        var normals=new Vector3[vertices.Length];
        for(int i=0;i<indices.Length;i+=3)
        {
            int a=indices[i],b=indices[i+1],c=indices[i+2];
            var normal=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]);
            normals[a]+=normal;normals[b]+=normal;normals[c]+=normal;
        }
        for(int i=0;i<normals.Length;i++)normals[i].Normalize();
        return normals;
    }
}
