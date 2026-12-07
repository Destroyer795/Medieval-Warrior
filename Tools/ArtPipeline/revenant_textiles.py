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


def refresh():
    from PIL import Image
    directory=Path(__file__).resolve().parents[2]/"Assets/Resources/Revenants/Textures"
    colors=np.array(Image.open(directory/"Albedo.png").convert("RGBA"))
    normals=np.array(Image.open(directory/"Normal.png").convert("RGBA"))
    size=colors.shape[0]//4
    for tile,base in {1:(.67,.64,.57),12:(.59,.57,.51),13:(.72,.68,.57),14:(.43,.43,.40)}.items():
        tone,height=mail(size) if tile==14 else swatch(tile,size)
        dx=(np.roll(height,-1,1)-np.roll(height,1,1))*2
        dy=(np.roll(height,-1,0)-np.roll(height,1,0))*2
        n=np.stack((-dx,-dy,np.ones_like(dx)),-1)
        n/=np.linalg.norm(n,axis=-1,keepdims=True)
        top=(3-tile//4)*size; left=tile%4*size
        region=np.s_[top:top+size,left:left+size,:3]
        for target,values in ((colors,tone[:,:,None]*base),(normals,n*.5+.5)):
            target[region]=np.rint(np.clip(values[::-1],0,1)*255).astype(np.uint8)
    for name,target in (("Albedo",colors),("Normal",normals)):
        Image.fromarray(target).save(directory/(name+".png"))


if __name__=="__main__":refresh()
