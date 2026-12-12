"""Owner 2026-12-12: draws the icon of Armor Set Studio (a steel breastplate with a gold rim and a brush, on a dark rounded
square with a gold frame) and writes it as source/tools/OfflineDaoc.ArmorSets/armor-set-studio.ico, 16 to 256 pixels.

    python -I make_armor_set_studio_icon.py

Needs Pillow. Run it again after changing the drawing, then rebuild Armor Set Studio.
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

OUT = Path(__file__).resolve().parents[2] / "source" / "tools" / "OfflineDaoc.ArmorSets" / "armor-set-studio.ico"
S=1024
img=Image.new("RGBA",(S,S),(0,0,0,0)); d=ImageDraw.Draw(img)
# background: dark rounded square with a subtle blue-grey gradient
bg=Image.new("RGBA",(S,S)); bd=ImageDraw.Draw(bg)
for y in range(S):
    t=y/S; bd.line([(0,y),(S,y)],fill=(int(38+20*(1-t)),int(44+22*(1-t)),int(62+30*(1-t)),255))
mask=Image.new("L",(S,S),0); ImageDraw.Draw(mask).rounded_rectangle([24,24,S-24,S-24],radius=190,fill=255)
img.paste(bg,(0,0),mask)
d=ImageDraw.Draw(img)
d.rounded_rectangle([24,24,S-24,S-24],radius=190,outline=(212,170,72,255),width=22)
# breastplate silhouette
def plate(scale,dx,dy):
    pts=[(300,250),(420,215),(512,265),(604,215),(724,250),(790,330),(760,420),(730,520),(735,640),(700,760),(600,840),(512,860),(424,840),(324,760),(289,640),(294,520),(264,420),(234,330)]
    return [(dx+(x-512)*scale+512,dy+(y-540)*scale+540) for x,y in pts]
d.polygon(plate(1.0,0,10),fill=(212,170,72,255))       # gold rim
inner=plate(0.9,0,22)
steel=Image.new("RGBA",(S,S)); sd=ImageDraw.Draw(steel)
for x in range(S):
    t=abs(x-470)/330; v=int(235-120*min(1,t)); sd.line([(x,0),(x,S)],fill=(v,v+4,v+12,255))
m2=Image.new("L",(S,S),0); ImageDraw.Draw(m2).polygon(inner,fill=255)
img.paste(steel,(0,0),m2)
d=ImageDraw.Draw(img)
# centre ridge and plate lines
d.line([(512,300),(512,830)],fill=(150,155,170,255),width=14)
for y,w in ((560,190),(660,175),(750,140)):
    d.arc([512-w,y-60,512+w,y+60],start=20,end=160,fill=(120,125,140,255),width=12)
# neck opening
d.ellipse([430,215,594,320],fill=(40,46,64,255))
d.arc([430,215,594,320],start=0,end=180,fill=(212,170,72,255),width=16)
# gold emblem (diamond) in the chest
d.polygon([(512,370),(560,440),(512,510),(464,440)],fill=(212,170,72,255),outline=(120,90,30,255))
# paintbrush across the lower right: the "studio"
d.line([(640,900),(900,640)],fill=(110,70,40,255),width=46)
d.line([(880,660),(930,610)],fill=(190,190,200,255),width=50)
d.polygon([(905,585),(955,635),(985,560)],fill=(200,40,40,255))
img=img.filter(ImageFilter.SMOOTH)
sizes = [256, 128, 64, 48, 32, 24, 16]
img.resize((256, 256), Image.LANCZOS).save(OUT, sizes=[(s, s) for s in sizes])
print(OUT)
