using System;
using UnityEngine;

[CreateAssetMenu(menuName="Medieval Warrior/Revenant roster")]
public sealed class RevenantAsset : ScriptableObject
{
    public const float LeftContactPhase=.12f,ContactDuration=.32f;
    [Serializable] public class BladeTrack
    {
        public float duration;
        public Vector3[] start,end;
        public void Sample(float time,out Vector3 a,out Vector3 b)
        {
            float f=Mathf.Clamp01(time/duration)*(start.Length-1);int lo=Mathf.FloorToInt(f),hi=Mathf.Min(lo+1,start.Length-1);
            a=Vector3.Lerp(start[lo],start[hi],f-lo);b=Vector3.Lerp(end[lo],end[hi],f-lo);
        }
    }
    [Serializable] public struct Grip
    {
        public Vector3 position,along,normal,distal,dorsal;
        public Quaternion rotation;
    }
    [Serializable] public class Form
    {
        public ZombieType type;
        public Mesh mesh,lod1,lod2;
        public Grip right,left;
        public RuntimeAnimatorController controller;
        public AnimationClip[] attacks;
        public Vector3 bladeBase,bladeTip;
        public Quaternion leftWristRest;
        public Mesh[] hair;
        public Mesh[] helmets,swords;
        public BladeTrack[] blades;
        public float walkSpeed=.25f,runSpeed=3.55f;
        public float compactSpeed=1.5f,walkPeriod=2f,runPeriod=.61f,idlePeriod=2f;

        public void TravelParameters(float speed,out float blend,out float cadence)
        {
            blend=Mathf.Min(speed,runSpeed);
            if(speed<=.005f){blend=0;cadence=1;return;}
            // Mecanim synchronizes the normalized time of the children. Blend
            // distance per cycle and duration before converting back to m/s.
            float w,distance,period;
            if(speed<walkSpeed)
            {
                w=speed/walkSpeed;
                distance=w*walkSpeed*walkPeriod;period=Mathf.Lerp(idlePeriod,walkPeriod,w);
            }
            else if(speed<compactSpeed)
            {
                w=Mathf.InverseLerp(walkSpeed,compactSpeed,speed);
                distance=Mathf.Lerp(walkSpeed*walkPeriod,compactSpeed*runPeriod,w);
                period=Mathf.Lerp(walkPeriod,runPeriod,w);
            }
            else
            {
                // The compact and extended sprints share their phase and duration.
                cadence=speed/blend;return;
            }
            cadence=speed*period/distance;
        }
    }
    public string[] bones;
    public Material surface;
    public Avatar avatar;
    public Material[] skinSurfaces;
    public Material hairSurface;
    public Form[] forms;
    public Form Get(ZombieType type)=>forms[(int)type];
}
