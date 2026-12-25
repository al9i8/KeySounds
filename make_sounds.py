"""Synthesizes the key sounds and a preview page. Run: python make_sounds.py"""
import base64, json, wave
import numpy as np

R = 44100
rng = np.random.default_rng(7)

def t(ms): return np.arange(int(R * ms / 1000)) / R

def noise(ms, lo, hi, decay_ms):
    x = t(ms)
    f = np.fft.rfft(rng.standard_normal(len(x)))
    hz = np.fft.rfftfreq(len(x), 1 / R)
    f *= 1 / (1 + (lo / np.maximum(hz, 1)) ** 4) / (1 + (hz / hi) ** 4)
    n = np.fft.irfft(f, len(x))
    return n / np.abs(n).max() * np.exp(-x / (decay_ms / 1000))

def tone(ms, hz, decay_ms, end_hz=None):
    x = t(ms)
    sweep = np.linspace(hz, end_hz or hz, len(x))
    return np.sin(2 * np.pi * np.cumsum(sweep) / R) * np.exp(-x / (decay_ms / 1000))

def mix(*parts):  # (start_ms, gain, signal)
    out = np.zeros(max(int(s * R / 1000) + len(p) for s, _, p in parts))
    for s, g, p in parts:
        i = int(s * R / 1000); out[i:i + len(p)] += g * p
    out[:22] *= np.linspace(0, 1, 22); out[-220:] *= np.linspace(1, 0, 220)
    return out / np.abs(out).max() * 0.8

SOUNDS = [  # key, English name and description, Arabic name and description, samples
    ("mac", "Quiet Mac", "Soft and short, like a MacBook keyboard", "ماك هادئ", "ناعم وقصير مثل كيبورد الماك بوك", mix(
        (0, 1, noise(60, 700, 3200, 7)), (0, .5, tone(60, 260, 10)), (32, .22, noise(40, 1500, 5000, 5)))),
    ("thock", "Deep thock", "Deep mechanical sound", "ثوك عميق", "ميكانيكي غميج، الأشهر هسه", mix(
        (0, .7, noise(120, 250, 1400, 14)), (0, 1, tone(120, 190, 26, 150)), (0, .35, tone(120, 420, 14)))),
    ("blue", "Blue click", "Sharp mechanical, two clicks", "كليك أزرق", "ميكانيكي حاد بطقتين", mix(
        (0, .9, noise(50, 2800, 9000, 4)), (0, .4, tone(50, 3400, 5)), (14, 1, noise(80, 900, 5000, 9)), (14, .3, tone(80, 520, 12)))),
    ("typewriter", "Typewriter", "An old metal strike", "آلة كاتبة", "ضربة معدن قديمة", mix(
        (0, 1, noise(90, 1200, 6500, 9)), (2, .35, tone(140, 2150, 28)), (2, .2, tone(140, 3230, 20)), (0, .6, tone(90, 140, 20)))),
    ("bubble", "Bubble", "Light and playful", "فقاعة", "خفيف ومرح", mix((0, 1, tone(90, 420, 22, 1050)))),
    ("red", "Red linear", "Smooth mechanical, no click", "خطي أحمر", "ميكانيكي ناعم بلا طقة", mix(
        (0, .6, noise(80, 500, 2600, 8)), (0, .8, tone(80, 310, 16, 260)))),
    ("wood", "Wood", "A knock on wood", "خشب", "دقة على خشب", mix(
        (0, 1, tone(110, 760, 14, 700)), (0, .5, tone(110, 1240, 8)), (0, .3, noise(30, 800, 3000, 4)))),
    ("water", "Water drop", "A drop falling into water", "قطرة ماي", "نقطة تنزل بالماي", mix(
        (0, .5, tone(60, 1500, 10, 900)), (28, 1, tone(120, 700, 30, 1500)))),
    ("crystal", "Crystal", "A clear glass chime", "كرستال", "رنة زجاج صافية", mix(
        (0, 1, tone(190, 1760, 45)), (0, .45, tone(190, 4400, 25)), (0, .2, noise(15, 3000, 9000, 3)))),
    ("arcade", "Old arcade", "A retro game beep", "لعبة قديمة", "بيب ألعاب الأتاري", mix(
        (0, 1, np.sign(tone(25, 660, 1000)) * .5), (25, 1, np.sign(tone(45, 990, 1000)) * .5 * np.exp(-t(45) / .02)))),
]

items = []
for key, en, en_desc, ar, ar_desc, s in SOUNDS:
    assert np.isfinite(s).all() and np.abs(s).max() <= 0.81 and len(s) / R < 0.25, key
    with wave.open(f"{key}.wav", "wb") as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(R)
        w.writeframes((s * 32767).astype("<i2").tobytes())
    items.append({"en": [en, en_desc], "ar": [ar, ar_desc], "wav": base64.b64encode(open(f"{key}.wav", "rb").read()).decode()})

open("sounds.txt", "w", encoding="utf-8").write("\n".join(f"{k}|{en}|{ar}" for k, en, _, ar, _, _ in SOUNDS))
open("preview.html", "w", encoding="utf-8").write("""<!DOCTYPE html>
<html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>KeySounds</title>
<style>
body{font-family:Cairo,"Segoe UI",sans-serif;background:#F0F4F7;color:#0C1F40;max-width:560px;margin:40px auto;padding:0 16px}
h1{font-size:24px;margin:0 0 4px}p{margin:0 0 20px}
button{display:block;width:100%;text-align:start;font:inherit;color:inherit;background:#fff;border:1px solid #D5DDE5;border-radius:10px;padding:12px 16px;margin-bottom:8px;cursor:pointer}
button b{display:block}button[aria-pressed=true]{border-color:#2C5EF5;box-shadow:inset 0 0 0 1px #2C5EF5}
button:focus-visible,textarea:focus-visible{outline:3px solid #0CA6E4;outline-offset:2px}
textarea{box-sizing:border-box;width:100%;height:110px;font:inherit;color:inherit;background:#fff;border:1px solid #8794A5;border-radius:6px;padding:12px;margin-top:6px}
label{display:block;margin-top:20px;font-weight:600}
</style>
<h1>KeySounds</h1><p id="intro">Click a sound to hear it, then type in the box to try it.</p>
<div id="list"></div><label for="box" id="try">Try typing</label><textarea id="box"></textarea>
<script>
const ar=navigator.language.startsWith('ar');
if(ar){document.documentElement.lang='ar';document.documentElement.dir='rtl';
 document.getElementById('intro').textContent='اضغط على صوت حتى تسمعه، وبعدين اكتب بالمربع وجرّبه.';
 document.getElementById('try').textContent='جرّب الكتابة'}
const items=__ITEMS__,ctx=new AudioContext(),list=document.getElementById('list');let cur=0;
const play=async()=>{await ctx.resume();const it=items[cur];
 it.buf??=await ctx.decodeAudioData(Uint8Array.from(atob(it.wav),c=>c.charCodeAt(0)).buffer);
 const s=ctx.createBufferSource();s.buffer=it.buf;s.playbackRate.value=.95+Math.random()*.1;s.connect(ctx.destination);s.start()};
items.forEach((it,i)=>{const b=document.createElement('button');const [name,desc]=ar?it.ar:it.en;b.innerHTML=`<b>${i+1}. ${name}</b>${desc}`;
 b.setAttribute('aria-pressed',i===0);b.onclick=()=>{cur=i;[...list.children].forEach((c,j)=>c.setAttribute('aria-pressed',j===i));play()};list.append(b)});
document.getElementById('box').onkeydown=e=>{if(!e.repeat)play()};
</script></html>""".replace("__ITEMS__", json.dumps(items, ensure_ascii=False)))
