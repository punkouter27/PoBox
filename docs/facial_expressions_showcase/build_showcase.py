"""Builds the PoBox facial-expressions showcase: animated GIFs + one interactive HTML page.

Run from the PoBox repo root:  python docs/facial_expressions_showcase/build_showcase.py
Inputs : docs/face_captures/*.png (made by the FacialExpressionLab play-mode capture)
Outputs: docs/facial_expressions_showcase/media/*.gif|png and PoBox_Facial_Expressions_Showcase.html
"""

import json
import os
import shutil

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
CAP = os.path.normpath(os.path.join(HERE, "..", "face_captures"))
MEDIA = os.path.join(HERE, "media")
FIGHTERS = ["ALAN", "BOB", "GRANDMA", "GRANDPA", "KIM", "MATT", "NICK", "RACHEL", "SOKOL"]
MOODS = ["Neutral", "Happy", "Sad", "Angry", "Hurt", "Celebrate", "Dazed", "KnockedOut"]
LABEL = {"KnockedOut": "Knocked Out"}
BLURB = {
    "Neutral": "Calm, resting face.",
    "Happy": "A smile - landed a good punch or is ahead.",
    "Sad": "Down in the mouth - losing, or lost the fight.",
    "Angry": "Scowl - throwing a power punch or fired up after getting up.",
    "Hurt": "Wince - just got hit.",
    "Celebrate": "Big grin, mouth open - scored a knockdown or won.",
    "Dazed": "Glassy, half-closed eyes - rocked and wobbly.",
    "KnockedOut": "Eyes shut, slack mouth - down for the count.",
}


def font(size):
    for p in ("C:/Windows/Fonts/arialbd.ttf", "C:/Windows/Fonts/arial.ttf"):
        if os.path.exists(p):
            return ImageFont.truetype(p, size)
    return ImageFont.load_default()


def caption(img, text, size):
    img = img.convert("RGB")
    d = ImageDraw.Draw(img)
    f = font(size)
    w = d.textlength(text, font=f)
    pad = 8
    x = (img.width - w) / 2
    y = img.height - size - 2 * pad
    d.rounded_rectangle([x - pad, y - pad / 2, x + w + pad, y + size + pad], 8, fill=(10, 14, 24))
    d.text((x, y + 2), text, font=f, fill=(255, 255, 255))
    return img


def save_gif(frames, path, ms):
    frames[0].save(path, save_all=True, append_images=frames[1:], duration=ms, loop=0, optimize=True)


def main():
    if os.path.isdir(MEDIA):
        shutil.rmtree(MEDIA)
    os.makedirs(MEDIA)

    # lineup gif (all nine at once)
    frames = []
    for m in MOODS:
        im = Image.open(os.path.join(CAP, f"lineup_{m}.png")).convert("RGB")
        im = im.crop((300, 230, 1500, 600)).resize((960, 296))
        frames.append(caption(im, LABEL.get(m, m).upper(), 26))
    save_gif(frames, os.path.join(MEDIA, "lineup.gif"), 1300)

    # per-fighter gifs + thumbs
    for f in FIGHTERS:
        frames = []
        for m in MOODS:
            im = Image.open(os.path.join(CAP, f"{f}_{m}.png")).convert("RGB").resize((320, 320))
            frames.append(caption(im, LABEL.get(m, m), 22))
            Image.open(os.path.join(CAP, f"{f}_{m}.png")).convert("RGB").resize((256, 256)).save(
                os.path.join(MEDIA, f"{f}_{m}.jpg"), quality=88
            )
        save_gif(frames, os.path.join(MEDIA, f"{f}.gif"), 1000)
    # big hero close-up for the annotated screenshot
    shutil.copy(os.path.join(CAP, "MATT_Hurt.png"), os.path.join(MEDIA, "annotated_hurt.png"))
    shutil.copy(os.path.join(CAP, "lineup_Happy.png"), os.path.join(MEDIA, "lineup_Happy.png"))

    presets = json.load(
        open(os.path.join(HERE, "..", "..", "Assets", "_Project", "Data", "Resources", "FaceExpressionPresets.json"))
    )
    bars = {p["mood"]: p for p in presets["moods"]}

    data = {"fighters": FIGHTERS, "moods": MOODS, "label": LABEL, "blurb": BLURB}
    html = TEMPLATE.replace("__DATA__", json.dumps(data)).replace("__BARS__", json.dumps(bars))
    out = os.path.join(HERE, "PoBox_Facial_Expressions_Showcase.html")
    with open(out, "w", encoding="utf-8") as fh:
        fh.write(html)
    print("wrote", out)


TEMPLATE = r"""<!doctype html><html lang="en"><head><meta charset="utf-8">
<title>PoBox - Faces That React</title><meta name="viewport" content="width=device-width,initial-scale=1">
<style>
:root{--bg:#0e1320;--card:#161d30;--line:#2a3555;--txt:#e9eefc;--mut:#9fb0d4;--acc:#5aa2ff;--ok:#46d39a}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--txt);font:16px/1.55 Segoe UI,Arial,sans-serif}
.wrap{max-width:1100px;margin:auto;padding:24px}
h1{font-size:2.2rem;margin:.2em 0}h2{margin-top:2.2em;border-bottom:1px solid var(--line);padding-bottom:.3em}
.sub{color:var(--mut);font-size:1.1rem}.card{background:var(--card);border:1px solid var(--line);border-radius:14px;padding:18px;margin:14px 0}
img{max-width:100%;border-radius:10px;display:block}.hero img{margin:auto}
.btns{display:flex;flex-wrap:wrap;gap:8px;margin:10px 0}button{background:#1d2742;color:var(--txt);border:1px solid var(--line);
border-radius:9px;padding:8px 12px;cursor:pointer;font:inherit}button.on{background:var(--acc);color:#04101f;border-color:var(--acc)}
.grid9{display:grid;grid-template-columns:repeat(auto-fill,minmax(150px,1fr));gap:10px}.grid9 div{text-align:center;font-size:.85rem;color:var(--mut)}
.matrix{display:grid;grid-template-columns:90px repeat(8,1fr);gap:4px;font-size:.75rem}.matrix img{border-radius:5px;cursor:pointer}
.matrix .h{color:var(--mut);display:flex;align-items:center;justify-content:center;text-align:center}
.matrix .hl{outline:2px solid var(--acc)}
.two{display:grid;grid-template-columns:1fr 1fr;gap:16px}@media(max-width:800px){.two{grid-template-columns:1fr}.matrix{font-size:.6rem}}
.ann{position:relative;max-width:520px;margin:auto}.pin{position:absolute;background:#ffd24a;color:#1a1400;font-weight:700;border-radius:12px;padding:2px 9px;font-size:.8rem;transform:translate(-50%,-50%);box-shadow:0 2px 8px #0008}
.line{position:absolute;height:2px;background:#ffd24a;transform-origin:left center}
table{border-collapse:collapse;width:100%}td,th{border-bottom:1px solid var(--line);padding:8px;text-align:left}th{color:var(--mut)}
.bar{height:10px;background:#0a0f1c;border-radius:6px;position:relative;margin:4px 0}.bar i{position:absolute;top:0;bottom:0;border-radius:6px;background:var(--acc)}
.tag{display:inline-block;background:#223055;border-radius:20px;padding:1px 10px;font-size:.8rem;margin:1px}
.note{border-left:4px solid #ffb74a;background:#2a2113;padding:10px 14px;border-radius:6px}
</style></head><body><div class="wrap">

<div class="hero"><h1>Faces That React</h1>
<p class="sub">PoBox fighters now make real facial expressions - they wince when hit, grin when they win, and look dazed when rocked.</p>
<img src="media/lineup.gif" alt="All nine fighters cycling through eight expressions" style="width:100%;max-width:960px">
<p class="sub" style="text-align:center;margin-top:6px">All nine fighters cycling through the eight expressions (animated). Left to right: Sokol, Rachel, Nick, Matt, Kim, Grandpa, Grandma, Bob, Alan.</p></div>

<h2>What's new, in plain words</h2>
<div class="card"><ul>
<li><b>Real 3D faces.</b> Each of the 9 fighters can now move their eyebrows, eyes, cheeks and jaw - the face itself bends, it isn't a sticker.</li>
<li><b>Eight moods:</b> Neutral, Happy, Sad, Angry, Hurt, Celebrate - and two new boxing ones you asked for, <b>Dazed</b> and <b>Knocked Out</b>.</li>
<li><b>Faces react in real fights.</b> Getting punched, being knocked down, getting back up, blocking, winning or losing all change the face automatically.</li>
<li><b>Voices move the face.</b> When a fighter grunts or shouts, the mouth opens along with it, on top of the mood.</li>
<li><b>A new demo room</b> (the "Facial Expression Lab") lets you pick any fighter, any mood, tweak how strong the faces are, and save your tuning.</li>
</ul></div>

<h2>Try it: pick a mood, watch all nine faces change</h2>
<div class="card"><div class="btns" id="moodBtns"></div>
<div id="moodBlurb" class="sub"></div><div class="grid9" id="grid9"></div></div>

<h2>Meet each fighter (animated)</h2>
<div class="card"><div class="btns" id="fighterBtns"></div>
<div class="two"><div><img id="fighterGif" alt="fighter expressions"></div>
<div><p class="sub" id="fighterText"></p><p>Each fighter is tuned separately - for example Matt's face is pushed harder than Grandma's so the expressions read the same on screen.</p></div></div></div>

<h2>Annotated close-up</h2>
<div class="card two"><div class="ann"><img src="media/annotated_hurt.png" alt="Hurt expression close-up">
<span class="pin" style="left:50%;top:38%">Eyebrows pulled up</span>
<span class="pin" style="left:50%;top:51%">Eyes squeezed</span>
<span class="pin" style="left:50%;top:84%">Mouth pulled down</span></div>
<div><p>This is the <b>Hurt</b> face, shown the moment a punch lands. Three things change together:</p>
<ul><li>the <b>eyebrows</b> rise and bunch up,</li><li>the <b>eyes</b> nearly shut as if flinching,</li><li>the <b>mouth</b> turns down and tightens.</li></ul>
<p>Mixing a few simple movements like these is how all eight moods are made.</p></div></div>

<h2>The full grid - 9 fighters x 8 moods</h2>
<div class="card"><p class="sub">Click any face to enlarge it. Hover a row or column name to see the fighter or mood.</p>
<div class="matrix" id="matrix"></div><div id="big" style="margin-top:12px"></div></div>

<h2>When do faces change in a fight?</h2>
<div class="card"><table><tr><th>What happens</th><th>Face</th></tr>
<tr><td>A fighter gets hit</td><td><span class="tag">Hurt</span> (longer for bigger punches)</td></tr>
<tr><td>A fighter lands a big clean punch</td><td><span class="tag">Happy</span> or <span class="tag">Angry</span></td></tr>
<tr><td>A fighter is knocked down or counted out</td><td><span class="tag">Knocked Out</span></td></tr>
<tr><td>A fighter knocks the other down</td><td><span class="tag">Celebrate</span></td></tr>
<tr><td>A fighter gets back up</td><td><span class="tag">Angry</span></td></tr>
<tr><td>Throws a power punch, or blocks one</td><td><span class="tag">Angry</span> (brief)</td></tr>
<tr><td>Badly shaken but still standing</td><td><span class="tag">Dazed</span></td></tr>
<tr><td>Losing, or backed against the ropes</td><td><span class="tag">Sad</span></td></tr>
<tr><td>Winning the fight / losing the fight</td><td><span class="tag">Celebrate</span> / <span class="tag">Sad</span></td></tr>
<tr><td>Grunts, shouts or groans</td><td>The matching mood, and the mouth opens with the sound</td></tr></table></div>

<h2>How each mood is built</h2>
<div class="card"><p class="sub">Every mood is just four dials. Bars show how far each dial is turned (centre line = none).</p><div id="dials"></div></div>

<h2>The demo room</h2>
<div class="card two"><div><img src="media/lineup_Happy.png" alt="Facial Expression Lab lineup"></div>
<div><p>Open the scene <b>FacialExpressionLab</b> (menu: PoBox &gt; Tools &gt; Build Facial Expression Lab Scene).</p>
<ul><li><b>Keys 1-8</b> pick a mood, <b>A</b> shows everyone, <b>arrow keys</b> zoom in on one fighter.</li>
<li><b>Space</b> makes the fighter speak in their own voice, mouth moving.</li>
<li><b>Sliders</b> change how big a smile, frown, brow or open mouth is; <b>Save</b> keeps it for real fights.</li>
<li><b>Auto</b> cycles through all moods on its own.</li></ul></div></div>

<h2>Good to know</h2>
<div class="note">The animated pictures above cycle through photos taken in the demo room, not footage of a real fight. The fight reactions in the table are built in and tested by logic, but haven't yet been filmed in a live match.</div>
</div>
<script>
const D=__DATA__,B=__BARS__;const $=s=>document.querySelector(s);const L=m=>D.label[m]||m;
let mood="Happy",fighter="MATT";
function btn(parent,items,cur,fn,label){parent.innerHTML="";items.forEach(i=>{const b=document.createElement("button");b.textContent=label?label(i):i;b.className=i===cur?"on":"";b.onclick=()=>{fn(i)};parent.appendChild(b)})}
function drawMood(){btn($("#moodBtns"),D.moods,mood,m=>{mood=m;drawMood()},L);$("#moodBlurb").textContent=D.blurb[mood];
$("#grid9").innerHTML=D.fighters.map(f=>`<div><img src="media/${f}_${mood}.jpg" alt="${f} ${mood}">${f}</div>`).join("")}
function drawFighter(){btn($("#fighterBtns"),D.fighters,fighter,f=>{fighter=f;drawFighter()});$("#fighterGif").src=`media/${fighter}.gif`;
$("#fighterText").textContent=`${fighter} cycling through all eight moods: `+D.moods.map(L).join(", ")+"."}
function drawMatrix(){let h='<div class="h"></div>'+D.moods.map(m=>`<div class="h">${L(m)}</div>`).join("");
D.fighters.forEach(f=>{h+=`<div class="h">${f}</div>`+D.moods.map(m=>`<img src="media/${f}_${m}.jpg" title="${f} - ${L(m)}" data-f="${f}" data-m="${m}">`).join("")});
$("#matrix").innerHTML=h;document.querySelectorAll("#matrix img").forEach(i=>i.onclick=()=>{
$("#big").innerHTML=`<div class="two"><img src="media/${i.dataset.f}_${i.dataset.m}.jpg" style="width:320px"><div><h3>${i.dataset.f} - ${L(i.dataset.m)}</h3><p>${D.blurb[i.dataset.m]}</p></div></div>`;
document.querySelectorAll("#matrix img").forEach(x=>x.classList.remove("hl"));i.classList.add("hl")})}
function drawDials(){const names={smile:["Frown","Smile"],brow:["Angry brows","Raised brows"],eyeOpen:["Eyes shut","Eyes wide"],mouthOpen:["Mouth closed","Mouth open"]};
$("#dials").innerHTML=D.moods.map(m=>{const p=B[m];return `<div style="margin:12px 0"><b>${L(m)}</b>`+["smile","brow","eyeOpen","mouthOpen"].map(k=>{const v=p[k],c=(k==="smile"||k==="brow");
const left=c?(v<0?50+v*50:50):0,w=c?Math.abs(v)*50:v*100;const start=c?(v<0?50+v*50:50):0;
return `<div style="display:flex;gap:10px;align-items:center;font-size:.85rem"><span style="width:200px;color:#9fb0d4">${names[k][0]} / ${names[k][1]}</span><div class="bar" style="flex:1"><i style="left:${start}%;width:${w}%"></i></div></div>`}).join("")+`</div>`}).join("")}
drawMood();drawFighter();drawMatrix();drawDials();
</script></body></html>"""

if __name__ == "__main__":
    main()
