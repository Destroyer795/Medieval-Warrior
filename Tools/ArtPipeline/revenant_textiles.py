"""Periodic cloth swatches shared by the Blender bake and a fast atlas refresh."""
import math
from pathlib import Path

import numpy as np


def swatch(tile, size):
    rng=np.random.default_rng(14900+tile)
    y,x=np.mgrid[:size,:size]/size
    tau=math.tau
    def field(spread):
        freq=np.fft.fftfreq(size)
        kernel=np.exp(-2*math.pi**2*spread**2*(freq[:,None]**2+freq[None,:]**2))
        noise=np.fft.ifft2(np.fft.fft2(rng.normal(size=x.shape))*kernel).real
        return noise/max(noise.std(),1e-6)
    nap=field(1.3); mottling=field(19); faded=field(48)
    # Irregular yarn spacing, a two-over twill for the outer wool, and a
    # closer plain weave for hose and the lighter linen facings.
    threads={1:56,12:74,13:66}[tile]
    warp=x*threads+.16*np.sin(tau*(2*y+x))+.12*field(11)
    weft=y*threads+.14*np.cos(tau*(3*x+y))+.10*field(13)
    ridgeX=(.5+.5*np.cos(warp*tau))**1.6
    ridgeY=(.5+.5*np.cos(weft*tau))**1.6
    crossing=.5+.5*np.sin((warp+weft)*tau/(4 if tile==1 else 2))
    yarn=ridgeX*crossing+ridgeY*(1-crossing)
    slubs=np.maximum(field(3)-1.15,0)*ridgeY
    tone=.86+.10*yarn+.022*nap+.035*mottling+.024*faded+.026*slubs
    height=.105*yarn+.016*nap+.018*slubs
    return tone,height


def mail(size):
    # Alternating slant, offset rows and dark backing keep the interlocked
    # links legible as a relief even under entirely diffuse lighting.
    y,x=np.mgrid[:size,:size]/size
    wire=np.zeros_like(x)
    row=np.floor(y*38)
    for offset in (-1,0,1):
        r=row+offset
        cy=y*38-r-.5
        cx=(x*24+(r%2)*.5)%1-.5
        lean=np.where(r%2==0,1,-1)
        d=np.sqrt(((cx+.095*lean*cy)/.41)**2+(cy/.73)**2)
        wire=np.maximum(wire,np.exp(-((d-1)/.20)**2))
    tarnish=np.random.default_rng(3361).normal(0,.024,x.shape)
    return .35+.51*wire+tarnish, .27*wire


# Base colours are authored in sRGB. Packed R is metal coverage, G is cavity
# visibility and A is smoothness. All fields tile before atlas packing.
def material_maps(tile, tile_size):
    gutter=tile_size//64
    size=tile_size-2*gutter
    bases=[(.47,.50,.41),(.72,.68,.61),(.38,.39,.395),(.37,.245,.16),
           (.75,.68,.52),(.45,.34,.22),(.49,.39,.235),(.46,.46,.40),
           (.23,.185,.145),(.20,.175,.15),(.23,.048,.036),(.43,.15,.12),
           (.64,.61,.55),(.76,.71,.59),(.52,.52,.50)]
    y,x=np.mgrid[:size,:size]/size
    rng=np.random.default_rng(2410+tile)
    freq=np.fft.fftfreq(size)
    power=freq[:,None]**2+freq[None,:]**2
    def field(radius):
        n=np.fft.ifft2(np.fft.fft2(rng.normal(size=x.shape))*np.exp(-2*math.pi**2*radius**2*power)).real
        return n/max(n.std(),1e-6)
    macro=field(31);grain=field(2.3);fine=field(.85)
    height=.016*grain+.008*fine
    tone=.97+.055*macro+.027*grain
    cavity=np.clip(.16*(-grain-.2),0,1)
    metal=0.;smoothness=.09
    pigment=np.zeros((*x.shape,3))
    if tile in (1,12,13):
        tone,height=swatch(tile,size)
        tone=tone+.033*macro
        cavity=np.clip((.090-height)*5,0,.6)
        smoothness=.045
    elif tile==14:
        tone,height=mail(size);cavity=np.clip(1-height/.27,0,1)
        metal=.48*(1-cavity);smoothness=.09+.18*(1-cavity)
    elif tile in (2,6):
        corrosion=np.clip((macro+.27*grain-.20)*.65,0,1)
        pits=np.clip(-grain-.85,0,2)*corrosion
        height=.021*grain+.009*fine-.09*pits
        # Short incised marks with rounded, tapered ends on the hammered face.
        for _ in range(35):
            u=(x-rng.random()+.5)%1-.5;v=(y-rng.random()+.5)%1-.5
            angle=rng.normal(.2,.55);length=rng.uniform(.012,.067)
            along=u*np.sin(angle)+v*np.cos(angle);across=u*np.cos(angle)-v*np.sin(angle)
            height-=.085*np.exp(-(across/.0028)**2-(along/length)**4)
        cavity=np.clip(pits*.6+.18*corrosion,0,1)
        metal=(.72 if tile==2 else .59)*(1-.88*corrosion)
        smoothness=.32-.21*corrosion
        tone-=.10*corrosion+.08*pits
        pigment=corrosion[:,:,None]*np.array((.033,-.012,-.031) if tile==2 else (-.048,.013,.019))
    elif tile==3:
        # Smooth leather lands divided by fine, irregular compressed creases.
        cracks=np.exp(-(field(5)*4.8)**2)
        height=.042*grain-.094*cracks+.012*fine;tone-=.13*cracks
        cavity=cracks*.66;smoothness=.19-.10*cracks
    elif tile==5:
        phase=math.tau*(x*26+.54*np.sin(math.tau*y)+.19*field(20))
        rings=(.5+.5*np.cos(phase))**4
        height=.07*rings+.017*grain;tone+=.12*rings-.04
        cavity=1-rings;smoothness=.115
    elif tile in (8,9,11):
        phase=math.tau*((87 if tile==8 else 55)*x+.36*np.sin(math.tau*3*y)+.18*field(23))
        fibres=(.5+.5*np.cos(phase))**2
        height=.067*fibres+.012*grain;tone+=.22*(fibres-.4)
        cavity=.6*(1-fibres);smoothness=.16 if tile==11 else .065
    elif tile==4:
        pits=np.clip(-field(3)-1,0,2)
        height-=.065*pits;tone-=.09*pits;cavity=np.clip(pits,0,1)
    elif tile==7:
        smoothness=.29
    elif tile==10:
        height+=.045*grain;smoothness=.14
    color=np.clip(tone[:,:,None]*np.array(bases[tile])+pigment,0,1)
    dx=(np.roll(height,-1,1)-np.roll(height,1,1))*2
    dy=(np.roll(height,-1,0)-np.roll(height,1,0))*2
    normal=np.stack((-dx,-dy,np.ones_like(dx)),-1)
    normal/=np.linalg.norm(normal,axis=-1,keepdims=True)
    mask=np.ones((*x.shape,4));mask[:,:,0]=metal;mask[:,:,1]=1-.30*cavity
    mask[:,:,2]=0;mask[:,:,3]=np.clip(smoothness+.012*grain,.02,.42)
    return tuple(np.pad(layer,((gutter,gutter),(gutter,gutter),(0,0)),mode='wrap')
                 for layer in (color,normal*.5+.5,mask))


def refresh():
    from PIL import Image
    directory=Path(__file__).resolve().parents[2]/"Assets/Resources/Revenants/Textures"
    names=("Albedo","Normal","Surface")
    maps=[np.array(Image.open(directory/(name+".png")).convert("RGBA")) for name in names]
    size=maps[0].shape[0]//4
    for tile in range(15):
        top=(3-tile//4)*size;left=tile%4*size
        for target,values in zip(maps,material_maps(tile,size)):
            target[top:top+size,left:left+size,:values.shape[2]]=np.rint(values[::-1]*255).astype(np.uint8)
    for name,target in zip(names,maps):
        Image.fromarray(target).save(directory/(name+".png"))


if __name__=="__main__":refresh()
