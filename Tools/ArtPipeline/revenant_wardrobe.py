"""Fit late-medieval dress to the editable rigs and their three Unity body LODs.

Run after revenants.py and before the Unity roster import. The intermediate keeps
its original stream lengths so a tailor can iterate without rebuilding anatomy.
"""
import json
import math
from pathlib import Path

import bpy
import numpy as np
from mathutils.kdtree import KDTree

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "ArtSource/Revenants/Revenants.blend"
EXPORT = ROOT / "Tools/ArtPipeline/Revenants/meshes.json"
RIG = json.loads((EXPORT.parent / "rig.json").read_text())["bones"]
BONES = [bone["name"] for bone in RIG]
# Long belted gown, vented running cote, heavy quilted skirts, separate hood,
# butcher's apron, arming skirts and two cloth-covered coats of plates.
HEMS = dict(Walker=.595, Runner=.73, Brute=.77, Spitter=.655, Bloater=.69,
            Warlord=.72, Swordsman=.68, Bulwark=.72)
PLATED = {"Swordsman": 1.12, "Bulwark": 1.18}
MATERIALS = {1:"Burial linen", 3:"Old oxblood leather", 6:"Tarnished bronze",
             12:"Trouser linen", 13:"Faded facing", 14:"Faded facing", 15:"Faded facing",
             16:"Riveted mail"}
STREAMS = ("vertices","normals","colors","uv","tiles","skinIndices","skinWeights","triangles")


def clamp(t):
    return max(0., min(1., t))


def smooth(t):
    t = clamp(t)
    return t*t*(3-2*t)


def bone(name):
    return BONES.index("Base Human"+name)


def fabric(kind, label):
    if label=="Riveted mail" and label not in bpy.data.materials:
        mat=bpy.data.materials["Oxidised iron"].copy();mat.name=label
        for node in mat.node_tree.nodes:
            if node.type=="VECT_MATH" and node.operation=="ADD":
                node.inputs[1].default_value=((2+.013)/4,(3+.013)/4,0)
    named=bpy.data.materials.get(kind+" worn "+label) or bpy.data.materials.get(label)
    return named or next(m for m in bpy.data.materials if m.name.endswith(" worn "+label))


def lower_weights(height, side):
    # Side and rear gores travel with their thigh. The waist sits on the pelvis.
    leg = .94 * smooth((1.015-height)/.30)
    right = smooth((side+.30)/.60)
    lumbar=.86*smooth((height-.915)/.15)
    return {"Pelvis":(1-leg)*(1-lumbar), "Spine1":(1-leg)*lumbar,
            "LLegThigh":leg*(1-right), "RThigh":leg*right}


def upper_weights(height):
    rib = smooth((height-1.12)/.29)
    return {"Spine2":1-rib,"Ribcage":rib}


def joint(name):
    p=RIG[bone(name)]["position"]
    return np.array([p["x"],p["y"],p["z"]])


def sections(rig):
    # Project actual skin and sewn underlayers onto horizontal supporting
    # planes. Intersect their half-spaces to fit waist, seat and thigh envelopes.
    points = []
    for ob in rig.children:
        if ob.type != "MESH" or not any(s in ob.name for s in
                ("anatomical body","sewn breeches","burial jerkin","sword belt","cuirass")):
            continue
        # The anatomical mesh retains unreferenced source points for removed
        # fingers and covered flesh. Only rendered faces can support a garment.
        used={i for f in ob.data.polygons for i in f.vertices}
        for i in used:
            v=ob.data.vertices[i]
            if not v.groups:
                continue
            group = ob.vertex_groups[max((g for g in v.groups if ob.vertex_groups[g.group].name in BONES),key=lambda g:g.weight).group].name
            if any(s in group for s in ("Arm","Digit","Head","Neck")):
                continue
            x,y,h = v.co
            if .49 < h < 1.49 and abs(x)<.32:
                points.append((x,-y,h))
    p = np.array(points)
    levels = np.arange(.52,1.471,.025)
    angles = np.arange(64)*math.tau/64
    axes = np.array([np.sin(angles),np.cos(angles)]).T
    center = np.array([0.,-.028])
    section = []
    for h in levels:
        ring = p[np.abs(p[:,2]-h)<.032,:2] - center
        if not len(ring):
            ring=p[np.argsort(np.abs(p[:,2]-h))[:24],:2]-center
        support = (ring @ axes.T).max(axis=0)
        dots = axes @ axes.T
        section.append(np.min(support[None,:]/np.maximum(dots,.00001),axis=1))
    radii = np.array(section)
    if np.max(radii[levels<1.05])>.36:
        raise ValueError(rig.name+" waist exceeds the hip and thigh envelope")
    def radius(a,h):
        i = (a % math.tau)*64/math.tau
        lo = int(i)%64
        return np.interp(h,levels,radii[:,lo])*(1-i%1)+np.interp(h,levels,radii[:,(lo+1)%64])*(i%1)
    return radius


class Tailor:
    def __init__(self, kind, rig, part, lod, radius):
        self.kind,self.rig,self.part,self.lod,self.radius = kind,rig,part,lod,radius

    def patch(self, label, tile, cols, rows, sample, closed=False):
        # Coordinates are (right, up, forward), matching the body's Unity bind pose.
        p,uv,weights,colors,faces = [],[],[],[],[]
        for j in range(rows+1):
            for i in range(cols+1):
                u,t = i/cols,j/rows
                point,ws,shade = sample(u,t)
                p.append(point); weights.append(ws)
                uv.append((u,t))
                colors.append((shade,shade*.98,shade*.94,1.))
        for j in range(rows):
            for i in range(cols):
                a=j*(cols+1)+i
                faces.append((a,a+1,a+cols+2,a+cols+1))
        # Keep ring diameters and woven thread density consistent on panels
        # of very different sizes. Close circular pieces on a full repeat.
        grid=np.array(p).reshape(rows+1,cols+1,3)
        width=np.linalg.norm(np.diff(grid,axis=1),axis=2).sum(axis=1).mean()
        height=np.linalg.norm(np.diff(grid,axis=0),axis=2).mean(axis=1)
        repeats=max(1,round(width/.265)) if closed else width/.265
        vertical=np.r_[0.,np.cumsum(height)]/(.265*3)
        uv=[(i/cols*repeats/3,vertical[j]) for j in range(rows+1) for i in range(cols+1)]
        mesh=bpy.data.meshes.new(label)
        mesh.from_pydata([(x,-z,y) for x,y,z in p],[],faces)
        mesh.update(); mesh.calc_loop_triangles()
        normals = [v.normal.copy() for v in mesh.vertices]
        if closed:
            for j in range(rows+1):
                i=j*(cols+1)
                normals[i]=normals[i+cols]=(normals[i]+normals[i+cols]).normalized()
        part=self.part
        offset=len(part["vertices"])
        for i,(x,y,z) in enumerate(p):
            n=normals[i]
            part["vertices"].append(dict(x=round(x,6),y=round(y,6),z=round(z,6)))
            part["normals"].append(dict(x=n.x,y=n.z,z=-n.y))
            part["uv"].append(dict(x=uv[i][0],y=uv[i][1]))
            part["colors"].append(dict(zip("rgba",colors[i])))
            part["tiles"].append(tile)
            skin=sorted(((bone(k),w) for k,w in weights[i].items() if w>0),key=lambda pair:-pair[1])
            skin += [(0,0)]*(4-len(skin))
            part["skinIndices"].extend(b for b,w in skin)
            part["skinWeights"].extend(round(w,7) for b,w in skin)
        part["triangles"].extend(offset+i for tri in mesh.loop_triangles for i in tri.vertices)
        if self.lod:
            bpy.data.meshes.remove(mesh)
            return
        ob=bpy.data.objects.new(label,mesh)
        self.rig.users_collection[0].objects.link(ob)
        ob.parent=self.rig
        ob["tailoring"]=True; ob["surface"]=tile
        base=MATERIALS[tile]
        mesh.materials.append(fabric(self.kind,base))
        for f in mesh.polygons:f.use_smooth=True
        mesh.normals_split_custom_set_from_vertices(normals)
        layer=mesh.uv_layers.new(name="Cloth grain")
        for loop in mesh.loops:layer.data[loop.index].uv=uv[loop.vertex_index]
        color=mesh.color_attributes.new(name="Decay",type="FLOAT_COLOR",domain="POINT")
        for i,c in enumerate(colors):color.data[i].color=c
        for i,ws in enumerate(weights):
            for k,w in ws.items():
                if w<=0:continue
                group=ob.vertex_groups.get("Base Human"+k) or ob.vertex_groups.new(name="Base Human"+k)
                group.add([i],w,"REPLACE")
        ob.modifiers.new("Tailored to the animation rig","ARMATURE").object=self.rig

    def dress(self):
        kind,lod=self.kind,self.lod
        hem=HEMS[kind]
        columns=(32,20,12)[lod]
        seed=list(HEMS).index(kind)*.76
        def skirt(a,t):
            s,c=math.sin(a),math.cos(a)
            vents=(.12 if kind in ("Runner","Swordsman") else .055)*abs(c)**20
            h=hem+(1-t)**3*(vents+.012*math.sin(3*a+seed)+.008*math.sin(7*a))+(1.063-hem)*t
            # Grain hangs from the belt; folds broaden toward the cut hem.
            fullness=.018+.039*(1-t)**1.4
            folds=(.010+.006*(1-t))*math.cos(9*a+.6*math.sin(3*a)+.65*t+seed)
            radius=self.radius(a,h)+fullness+folds*(1-.66*t)
            return (s*radius,h,-.028+c*radius),lower_weights(h,s),.78+.16*t+.035*math.cos(9*a+seed)
        def gown(u,t):return skirt(math.tau*u,t)
        if kind!="Bloater":
            self.patch("Gored wool skirt",1,columns,(5,4,3)[lod],gown,True)
            def binding(u,t):
                a=math.tau*u
                (x,h,z),ws,tone=skirt(a,t*.037)
                return (x+.002*math.sin(a),h,z+.002*math.cos(a)),ws,tone
            self.patch("Turned woven hem",13,columns,1,binding,True)
        if kind in ("Walker","Runner","Spitter","Bloater"):
            def apron(u,t):
                a=(u-.5)*(1.78+.28*(1-t))+.065*math.sin(2*t+seed)
                (x,h,z),ws,shade=skirt(a,t)
                h-=.058*(1-t)*(1-.26*abs(2*u-1))
                d=.012+.007*math.cos(math.pi*6*u)*(1-t)
                return (x+d*math.sin(a),h,z+d*math.cos(a)),ws,shade*.91
            self.patch("Tucked working apron",13 if kind=="Bloater" else 14,(14,9,6)[lod],(5,3,2)[lod],apron)
        def belt(u,t):
            a=math.tau*u
            (x,h,z),ws,shade=skirt(a,1)
            tilt=.009*math.sin(a-.5)
            return (x+.005*math.sin(a),h-.014+.030*t+tilt,z+.005*math.cos(a)),ws,.74+.09*t
        self.patch("Narrow hide girdle",3,columns,1,belt,True)
        if kind in ("Walker","Runner","Spitter"):
            # A shoulder hood thrown back. Its front point falls onto the
            # sternum; the folded hood pools behind the neck below the hair.
            def hood(u,t):
                a=math.tau*u;s,c=math.sin(a),math.cos(a)
                edge=1.407-.112*max(0,c)**5-.065*max(0,-c)**3+.008*math.sin(5*a)
                h=edge+(1.505+.018*max(0,-c)-edge)*t
                edgeR=self.radius(a,min(edge,1.435))+.025+.041*abs(s)**4
                neckR=.099+.025*max(0,-c)
                r=edgeR*(1-t)+neckR*t+.014*math.sin(math.pi*t)+.005*math.sin(8*a+.7*t)
                return (s*r,h,-.032+c*r),{"Ribcage":1.},.78+.12*t
            self.patch("Folded wool shoulder hood",13 if kind=="Spitter" else 15,columns,(5,3,2)[lod],hood,True)
        if kind in ("Brute","Warlord","Swordsman","Bulwark"):
            # The mail standard lies on the slope from the neck to the
            # shoulder. Give the breast and shoulder blades more coverage.
            def standard(u,t):
                a=math.tau*u;s,c=math.sin(a),math.cos(a)
                h0=1.414-.065*abs(c)**3+.006*math.cos(8*a)
                edge=self.radius(a,h0)+.011+.039*abs(s)**3
                h=h0+(1.49-h0)*t
                r=(1-t)*edge+t*(.089+.017*max(0,-c))+.012*math.sin(math.pi*t)
                return (s*r,h,-.025+c*r),upper_weights(h),.74+.13*t+.025*math.cos(8*a)
            self.patch("Draped mail standard",16,columns,(6,4,2)[lod],standard,True)
        if kind in PLATED:
            # Paired rivets pick out the hidden plate rows through a cloth face.
            def stud(a,h):
                def surface(u,t):
                    angle=a-.016*math.sin(u*math.tau)*(1-.97*t)
                    y=h+.004*math.cos(u*math.tau)*(1-.97*t)
                    front=np.interp(y,[1.005,1.15,1.30,1.42,1.465],[.137,.144,.158,.137,.094])
                    width=np.interp(y,[1.005,1.10,1.25,1.37,1.465],[.156,.174,.218,.227,.151])*PLATED[kind]
                    return (math.sin(angle)*width,y,-.025+math.cos(angle)*front*(.89+.11*PLATED[kind])+.003+.003*t),upper_weights(y),.79
                return surface
            for row in range(4 if lod==0 else 3):
                for a in (-.91,-.70,-.24,-.04,.49,.70):
                    self.patch("Peened coat rivet",6,6 if lod==0 else 4,1,stud(a,1.125+row*.062),True)

    def sleeves_and_hose(self):
        body=bpy.data.objects[self.kind+" continuous anatomical body"]
        names=[g.name.removeprefix("Base Human") for g in body.vertex_groups]
        positions=[]; influences=[]; primary=[]
        for v in body.data.vertices:
            x,y,h=v.co
            positions.append((x,h,-y))
            ws={names[g.group]:g.weight for g in v.groups if g.weight>.0001 and "Base Human"+names[g.group] in BONES}
            influences.append(ws)
            primary.append(max(ws,key=ws.get) if ws else "")
        points=np.array(positions)
        sides=[("L",-1),("R",1)]
        cols=(20,12,8)[self.lod]
        for side,sign in sides:
            clauses=(side+"ArmUpperarm",side+"ArmForearm",side+"ArmTwist",side+"ArmPalm")
            arm=np.array([i for i,g in enumerate(primary) if g.startswith(clauses)])
            leg=np.array([i for i,g in enumerate(primary) if g.startswith(side) and
                          ("Thigh" in g or "Calf" in g or "Foot" in g or "LegDigit" in g or "RDigit" in g)])
            def skin_lookup(indices):
                tree=KDTree(len(indices))
                for i in indices:tree.insert(points[i],int(i))
                tree.balance()
                def skin(point):
                    merged={}
                    for _,idx,dist in tree.find_n(point,4):
                        for g,w in influences[idx].items():
                            merged[g]=merged.get(g,0)+w/(.002+dist)**2
                    best=sorted(merged.items(),key=lambda pair:-pair[1])[:4]
                    total=sum(w for _,w in best)
                    return {g:w/total for g,w in best}
                return skin
            def sleeve_or_hose(label,tile,indices,start,hinge,end,ease,rows):
                cloud=points[indices];skin=skin_lookup(indices)
                def shape(u,t):
                    if t<.48:
                        center=start+(hinge-start)*t/.48;axis=hinge-start
                    else:
                        center=hinge+(end-hinge)*(t-.48)/.52;axis=end-hinge
                    axis=axis/np.linalg.norm(axis)
                    right=np.cross(axis,[0,0,1]);right/=np.linalg.norm(right)
                    forward=np.cross(right,axis)
                    a=math.tau*u
                    radial=right*math.sin(a)+forward*math.cos(a)
                    delta=cloud-center
                    slab=delta[np.abs(delta@axis)<.024]
                    if not len(slab):slab=delta[np.argsort(np.abs(delta@axis))[:12]]
                    # Support in the sampled direction follows muscle and bone.
                    # The eased cuff takes out fullness toward the wrist or ankle.
                    r=max(.022,np.max(slab@radial)) + ease*(.40+.60*math.sin(math.pi*t))+.002*math.sin(7*a+4*t)
                    if tile==12 and center[1]<.17:
                        # The instep projects forward through an ankle-height
                        # slice. End the stocking down inside the shoe opening.
                        tendon=.026+.008*abs(radial[2])
                        transition=smooth((center[1]-.102)/.068)
                        r=min(r,tendon)*(1-transition)+r*transition
                    pos=center+radial*r
                    return pos,skin(pos),.84+.08*math.sin(t*math.pi)+.025*math.cos(7*a+t)
                self.patch(label,tile,cols,rows,shape,True)
            shoulder=joint(side+"ArmUpperarm");elbow=joint(side+"ArmForearm");wrist=joint(side+"ArmPalm")
            # Cut from cuff toward shoulder so each panel's winding faces out.
            length=.80 if self.kind=="Walker" else .48 if self.kind=="Runner" else .66
            sleeve_or_hose("Fitted wool sleeve",1,arm,elbow+(wrist-elbow)*length,elbow,
                           shoulder+(elbow-shoulder)*.22,.012,(12,8,5)[self.lod])
            if self.kind=="Spitter":continue
            foot=joint("LLegFoot" if sign<0 else "RFoot")
            knee=joint("LLegCalf" if sign<0 else "RCalf");thigh=joint("LLegThigh" if sign<0 else "RThigh")
            ankle=foot.copy();ankle[1]=.073
            sleeve_or_hose("Bias-cut wool hose",12,leg,ankle,knee,
                           knee+(thigh-knee)*.96,.006,(14,9,6)[self.lod])
            skin=skin_lookup(leg)
            cloud=points[leg];cloud=cloud[cloud[:,1]<.113]
            heel=cloud[:,2].min()-.014; toe=cloud[:,2].max()+.026
            bottom=cloud[:,1].min()-.001
            def shoe(u,t):
                z=heel+(toe-heel)*t
                nearby=cloud[np.abs(cloud[:,2]-z)<.020]
                if not len(nearby):nearby=cloud[np.argsort(np.abs(cloud[:,2]-z))[:12]]
                xmin,xmax=nearby[:,0].min(),nearby[:,0].max()
                center=(xmin+xmax)*.5;cap=min(1.,max(.014,math.sin(math.pi*t)*6))
                width=((xmax-xmin)*.5+.008)*cap
                top=nearby[:,1].max()+.009
                a=math.tau*u;arch=max(0,math.sin(a))**.75
                h=bottom+.014*(1-cap)+(top-bottom)*arch*cap
                pos=(center+width*math.cos(a),h,z)
                return pos,skin(pos),.68+.18*arch-.05*t
            self.patch("Low leather turnshoe",3,cols,(16,10,7)[self.lod],shoe,True)


def restore_base(part):
    sizes=part.setdefault("untailoredLengths",{key:len(part[key]) for key in STREAMS})
    if "untrimmedLegTriangles" in part:part["triangles"]=part["untrimmedLegTriangles"].copy()
    for key,n in sizes.items():del part[key][n:]


def cover_legs(rig,part,lod):
    # Hose encloses the calf and foot on these forms. Remove the covered
    # anatomy and short breeches from the draw, including at distance.
    # Keep bind vertices and weights for gait and sole probes.
    hidden=[tile in (0,12,13) and pos["y"]<.755 for tile,pos in zip(part["tiles"],part["vertices"])]
    original=part.setdefault("untrimmedLegTriangles",part["triangles"].copy())
    indices=[]
    for i in range(0,len(original),3):
        a,b,c=original[i:i+3]
        if not (hidden[a] and hidden[b] and hidden[c]):indices.extend((a,b,c))
    part["triangles"]=indices
    if lod:return
    for ob in rig.children:
        if ob.type!="MESH" or ob.get("tailoring") or ob.get("surface") not in (0,12,13):continue
        ids=[v.index for v in ob.data.vertices if v.co.z<.755]
        if not ids:continue
        group=ob.vertex_groups.get("Covered by hose") or ob.vertex_groups.new(name="Covered by hose")
        group.add(ids,1,"REPLACE")
        mod=ob.modifiers.get("Hose coverage") or ob.modifiers.new("Hose coverage","MASK")
        mod.vertex_group=group.name;mod.invert_vertex_group=True


def main():
    bpy.ops.wm.open_mainfile(filepath=str(SOURCE))
    bpy.context.preferences.filepaths.save_version=0
    catalog=json.loads(EXPORT.read_bytes())
    parts={p["name"]:p for p in catalog["parts"]}
    for kind in HEMS:
        rig=bpy.data.objects[kind+" rig"]
        for ob in list(rig.children):
            if ob.get("tailoring"):
                mesh=ob.data; bpy.data.objects.remove(ob,do_unlink=True); bpy.data.meshes.remove(mesh)
        radius=sections(rig)
        if kind in PLATED:
            for ob in rig.children:
                if "forged cuirass" in ob.name or "shoulder bridge" in ob.name:
                    ob.data.materials[0]=fabric(kind,"Burial linen")
                    ob["surface"]=1
        for lod,suffix in enumerate(("","_LOD1","_LOD2")):
            part=parts[kind+suffix];restore_base(part)
            if kind in ("Walker","Runner"):cover_legs(rig,part,lod)
            if kind in PLATED:
                chest={bone("Ribcage"),bone("Spine2")}
                for i,tile in enumerate(part["tiles"]):
                    if tile==2 and part["skinIndices"][4*i] in chest and 1.0<part["vertices"][i]["y"]<1.475:
                        part["tiles"][i]=1
            tailor=Tailor(kind,rig,part,lod,radius)
            tailor.dress()
            if kind in ("Walker","Runner","Spitter"):tailor.sleeves_and_hose()
            print("TAILORED",part["name"],len(part["triangles"])//3,flush=True)
    tmp=EXPORT.with_suffix(".writing")
    with tmp.open("w") as f:json.dump(catalog,f,separators=(",",":"))
    tmp.replace(EXPORT)
    bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE),compress=True)


if __name__=="__main__":main()
