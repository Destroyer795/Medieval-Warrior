"""Update the packed roster textures and Principled materials in Blender."""
from pathlib import Path
import bpy


def finish_materials():
    for material in bpy.data.materials:
        if not material.use_nodes:
            continue
        nodes=material.node_tree.nodes
        links=material.node_tree.links
        surface=next((n for n in nodes if n.type=='TEX_IMAGE' and n.image and
                      Path(n.image.filepath).name=='Surface.png'),None)
        if surface is None:
            continue
        bs=next(n for n in nodes if n.type=='BSDF_PRINCIPLED')
        bs.inputs['Specular IOR Level'].default_value=.175
        offset=surface.inputs['Vector'].links[0].from_node
        cell=[int(c*4) for c in offset.inputs[1].default_value[:2]]
        offset.inputs[1].default_value=((cell[0]+.015625)/4,(cell[1]+.015625)/4,0)
        offset.inputs[0].links[0].from_node.inputs[3].default_value=.2421875
        skin=cell==[0,0]
        normal=next(n for n in nodes if n.type=='NORMAL_MAP')
        normal.inputs['Strength'].default_value=.80 if skin else .85
        if skin:
            bs.inputs['Metallic'].default_value=0
            bs.inputs['Roughness'].default_value=.905
            continue
        channels=nodes.get("Revenant surface channels") or nodes.new('ShaderNodeSeparateColor')
        channels.name="Revenant surface channels"
        links.new(surface.outputs['Color'],channels.inputs[0])
        links.new(channels.outputs['Red'],bs.inputs['Metallic'])
        rough=nodes.get("Revenant roughness") or nodes.new('ShaderNodeMath')
        rough.name="Revenant roughness";rough.operation='SUBTRACT'
        rough.inputs[0].default_value=1
        links.new(surface.outputs['Alpha'],rough.inputs[1])
        links.new(rough.outputs[0],bs.inputs['Roughness'])


def repack(directory):
    for label in ('Albedo','Normal','Surface','Skin0','Skin1','Skin2','Skin3','SkinNormal'):
        source=directory/(label+'.png')
        old=[image for image in bpy.data.images if Path(image.filepath).name==source.name]
        if not old:
            raise ValueError('Missing source image in roster: '+label)
        replacement=bpy.data.images.load(str(source),check_existing=False)
        if label in ('Normal','Surface','SkinNormal'):
            replacement.colorspace_settings.name='Non-Color'
        if label=='Surface':
            replacement.alpha_mode='CHANNEL_PACKED'
        replacement.pack()
        for image in old:
            image.user_remap(replacement)
            bpy.data.images.remove(image)
        replacement.name='Revenant reviewed '+label
    finish_materials()
