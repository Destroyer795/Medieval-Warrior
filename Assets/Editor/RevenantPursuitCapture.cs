using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

// Retarget two accelerating CMU performances offline. The game loads ordinary
// AnimationClips. No capture processing or file access runs on a spawned enemy.
internal sealed class RevenantPursuitCapture
{
    internal struct Limb
    {
        public Vector3 upperArm, forearm, thigh, ball;
        public float footPitch;
        public float Drive=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.90f,-.26f,upperArm.normalized.z));
        public static Limb Mix(Limb a, Limb b, float t) => new Limb {
            upperArm = Vector3.Lerp(a.upperArm,b.upperArm,t), forearm = Vector3.Lerp(a.forearm,b.forearm,t),
            thigh = Vector3.Lerp(a.thigh,b.thigh,t), ball = Vector3.Lerp(a.ball,b.ball,t),
            footPitch = Mathf.Lerp(a.footPitch,b.footPitch,t)
        };
    }

    internal struct Pose
    {
        public Limb left, right;
        public float pitch, shoulderTurn, hipTurn, bank, rise, lead;
        public float Reach(int side)
        {
            float drive=side==0?left.Drive:right.Drive;
            return drive*Mathf.Lerp(.58f,1,side==0?1-lead:lead);
        }
        public static Pose Mix(Pose a, Pose b, float t) => new Pose {
            left = Limb.Mix(a.left,b.left,t), right = Limb.Mix(a.right,b.right,t),
            pitch = Mathf.Lerp(a.pitch,b.pitch,t), shoulderTurn = Mathf.Lerp(a.shoulderTurn,b.shoulderTurn,t),
            hipTurn = Mathf.Lerp(a.hipTurn,b.hipTurn,t), bank = Mathf.Lerp(a.bank,b.bank,t),
            rise = Mathf.Lerp(a.rise,b.rise,t), lead = Mathf.Lerp(a.lead,b.lead,t)
        };
    }

    sealed class Take
    {
        public int start, release, opposite, oppositeRelease, end;
        public Pose[] poses;
        public Pose At(float frame)
        {
            int lo=Mathf.FloorToInt(frame);
            return Pose.Mix(poses[lo],poses[lo+1],frame-lo);
        }
    }

    readonly Take[] takes = {
        Read("127_07",39,65,79,103,121), Read("127_08",46,71,82,106,124)
    };

    public Pose Sample(ZombieType type, RevenantAsset.Footfall left, RevenantAsset.Footfall right)
    {
        int i=left.alternate?1:0;
        Take take=takes[i], previous=takes[1-i];
        float cross=RevenantAsset.ContactAt(type,1,i)-RevenantAsset.ContactAt(type,0,i);
        float t=left.elapsed;
        float frame=t<left.support ? Mathf.Lerp(take.start,take.release,t/left.support)
            : t<cross ? Mathf.Lerp(take.release,take.opposite,Mathf.InverseLerp(left.support,cross,t))
            : t<cross+right.support ? Mathf.Lerp(take.opposite,take.oppositeRelease,(t-cross)/right.support)
            : Mathf.Lerp(take.oppositeRelease,take.end,Mathf.InverseLerp(cross+right.support,left.period,t));
        Pose pose=take.At(frame);
        // Carry the preceding take through touchdown. The blend starts at its
        // exact end pose and ends while the new foot is firmly carrying weight.
        float overlap=frame-take.start;
        if(overlap>=9f)return pose;
        return Pose.Mix(previous.At(previous.end+overlap),pose,Mathf.SmoothStep(0,1,overlap/9f));
    }

    sealed class Joint
    {
        public string name;
        public int parent;
        public Vector3 offset;
        public string[] channels=Array.Empty<string>();
    }

    static float Number(string s)=>float.Parse(s,CultureInfo.InvariantCulture);
    static string[] Words(string s)=>s.Trim().Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
    static Take Read(string id,int start,int release,int opposite,int oppositeRelease,int end)
    {
        string path=Path.Combine("ArtSource","Revenants","Pursuit",id+".bvh");
        using var reader=File.OpenText(path);
        var joints=new List<Joint>();var parents=new Stack<int>();
        string line;
        while((line=reader.ReadLine())!=null && line.Trim()!="MOTION")
        {
            var w=Words(line);if(w.Length==0)continue;
            switch(w[0])
            {
                case "ROOT": case "JOINT": case "End":
                    int parent=parents.Count>0?parents.Peek():-1;
                    joints.Add(new Joint{name=w[0]=="End"?joints[parent].name+"End":w[1],parent=parent});
                    break;
                case "{": parents.Push(joints.Count-1);break;
                case "}": parents.Pop();break;
                case "OFFSET": joints[^1].offset=new Vector3(Number(w[1]),Number(w[2]),Number(w[3]));break;
                case "CHANNELS": joints[^1].channels=w.Skip(2).ToArray();break;
            }
        }
        int count=int.Parse(Words(reader.ReadLine())[^1],CultureInfo.InvariantCulture);
        float dt=Number(Words(reader.ReadLine())[^1]);
        if(end+10>=count||Mathf.Abs(dt-1f/120)>.0001f)throw new InvalidDataException("Unexpected pursuit capture "+path);
        var positions=new Vector3[count,joints.Count];
        var rotation=new Quaternion[joints.Count];
        for(int frame=0;frame<count;frame++)
        {
            var v=Words(reader.ReadLine());int k=0;
            for(int j=0;j<joints.Count;j++)
            {
                Joint joint=joints[j];Vector3 offset=joint.offset;Quaternion local=Quaternion.identity;
                foreach(string channel in joint.channels)
                {
                    float value=Number(v[k++]);
                    Vector3 axis=channel[0]=='X'?Vector3.right:channel[0]=='Y'?Vector3.up:Vector3.forward;
                    if(channel.EndsWith("position",StringComparison.Ordinal))offset+=axis*value;
                    else local*=Quaternion.AngleAxis(value,axis);
                }
                int p=joint.parent;
                positions[frame,j]=p<0?offset:positions[frame,p]+rotation[p]*offset;
                rotation[j]=p<0?local:rotation[p]*local;
            }
        }
        var index=joints.Select((bone,i)=>(bone.name,i)).ToDictionary(pair=>pair.name,pair=>pair.i);
        Vector3 P(int f,string name)=>positions[f,index[name]];
        var up=Vector3.up;
        var forward=Vector3.ProjectOnPlane(P(end,"Hips")-P(start,"Hips"),up).normalized;
        var right=Vector3.Cross(forward,up);
        if(Vector3.Dot(P(start,"RightArm")-P(start,"LeftArm"),right)<0)right=-right;
        // Mirror each right-foot-first take onto the roster's left-strike clock.
        Vector3 Actor(Vector3 v)=>new Vector3(-Vector3.Dot(v,right),v.y,Vector3.Dot(v,forward));
        float leg=Vector3.Distance(P(start,"LeftUpLeg"),P(start,"LeftLeg"))+Vector3.Distance(P(start,"LeftLeg"),P(start,"LeftFoot"));
        float scale=.82f/leg;
        var range=Enumerable.Range(start,end-start+1).ToArray();
        float meanHip=range.Average(f=>P(f,"Hips").y);
        float floor=range.Select(f=>Mathf.Min(P(f,"LeftToeBaseEnd").y,P(f,"RightToeBaseEnd").y)).OrderBy(h=>h).ElementAt(range.Length/10);
        Limb Side(int f,string side)
        {
            Vector3 Dir(string a,string b)=>Actor(P(f,side+b)-P(f,side+a)).normalized;
            var toe=P(f,side+"ToeBase");var footAxis=Dir("Foot","ToeBase");
            var ball=Actor(toe-P(f,"Hips"))*scale;
            ball.y=(Mathf.Min(toe.y,P(f,side+"ToeBaseEnd").y)-floor)*scale;
            return new Limb{upperArm=Dir("Arm","ForeArm"),forearm=Dir("ForeArm","Hand"),
                thigh=Dir("UpLeg","Leg"),ball=ball,footPitch=-Mathf.Atan2(footAxis.y,footAxis.z)*Mathf.Rad2Deg};
        }
        var poses=new Pose[count];
        for(int f=0;f<count;f++)
        {
            var chest=Actor((P(f,"RightArm")+P(f,"LeftArm")-P(f,"RightUpLeg")-P(f,"LeftUpLeg"))*.5f);
            var shoulders=Actor(P(f,"LeftArm")-P(f,"RightArm"));
            var hips=Actor(P(f,"LeftUpLeg")-P(f,"RightUpLeg"));
            poses[f]=new Pose{left=Side(f,"Right"),right=Side(f,"Left"),
                pitch=Mathf.Atan2(chest.z,chest.y)*Mathf.Rad2Deg,shoulderTurn=-Mathf.Atan2(shoulders.z,shoulders.x)*Mathf.Rad2Deg,
                hipTurn=-Mathf.Atan2(hips.z,hips.x)*Mathf.Rad2Deg,bank=Mathf.Atan2(shoulders.y,shoulders.x)*Mathf.Rad2Deg,
                rise=(P(f,"Hips").y-meanHip)*scale,lead=id=="127_07"?0:1};
        }
        return new Take{start=start,release=release,opposite=opposite,oppositeRelease=oppositeRelease,end=end,poses=poses};
    }
}
