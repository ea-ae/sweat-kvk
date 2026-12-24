"""Helps you make a song for SweatKVK's dynamic music. The format is described in docs/song-format.md.

  python song.py new song.mp3 "My song"      makes a folder with the audio and a first song.json
  python song.py click "My song"             writes click.wav: the song with a click on every beat, higher on the first of a bar
  python song.py jumps "My song"             suggests jumps, as lines for song.json
  python song.py listen "My song"            writes every jump in song.json to previews/, cut like in the app
  python song.py pack "My song"              makes the zip to import in Settings > Music

Needs Python 3.10 or newer and: pip install numpy scipy soundfile
new also finds the beats, which needs: pip install beat-this
Without that, give it the tempo of a song that was made to a click: new song.mp3 "My song" --bpm 120 --first 0.35
"""
import argparse, json, re, sys, zipfile
from pathlib import Path

import numpy as np
import soundfile as sf
from scipy.signal import butter, resample_poly, sosfilt, stft

RATE = 44100
CUT = RATE // 100  # samples of the crossfade at a jump. This and the next two are the same in SongPlayer.cs
MOST_GAIN = 6  # decibels
GAIN_FOR, GAIN_BACK = 2, 9  # seconds that the volume from before a jump stays, and in which it goes back to the song's own
BEFORE, AFTER = 5, 7  # seconds of a preview


# ---- Files

def read_song(folder):
    """song.json, which can have comments and trailing commas."""
    text = (folder / "song.json").read_text(encoding="utf-8-sig")
    string = r'("(?:\\.|[^"\\])*")'
    text = re.sub(string + r"|//[^\n]*|/\*.*?\*/", lambda m: m[1] or "", text, flags=re.S)
    text = re.sub(string + r"|,(?=\s*[\]}])", lambda m: m[1] or "", text)
    return json.loads(text)


def read_audio(file):
    """Always stereo, 44.1 kHz."""
    sound, rate = sf.read(file, dtype="float32", always_2d=True)
    if sound.shape[1] != 2:
        sound = np.repeat(sound.mean(1, keepdims=True), 2, 1)
    if rate != RATE:
        divisor = np.gcd(rate, RATE)
        sound = resample_poly(sound, RATE // divisor, rate // divisor, axis=0).astype("float32")
    return sound


def read_main(folder, song):
    track = song["tracks"]["main"]
    return read_audio(folder / track["file"])[track.get("skip", 0):]


def clock(time):
    return f"{int(time // 60)}:{time % 60:05.2f}"


# ---- new

def find_beats(file, per_bar):
    try:
        from beat_this.inference import File2Beats
    except ImportError:
        sys.exit("To find the beats: pip install beat-this\nOr give the tempo: --bpm 120 --first 0.35 (the time of the first beat of a bar)")
    beats, firsts = File2Beats(checkpoint_path="final0", device="cpu", dbn=False)(str(file))
    if len(beats) <= per_bar or len(firsts) == 0:
        sys.exit("No beats found. Give the tempo with --bpm and --first")
    # Every bar needs the same number of beats, so the bars begin where most of the found ones do.
    places = [int(np.argmin(abs(beats - f))) for f in firsts]
    offset = int(np.argmax(np.bincount([p % per_bar for p in places], minlength=per_bar)))
    odd = [beats[p] for p in places if p % per_bar != offset]
    if odd:
        print(f"{len(odd)} of {len(places)} bars seem to begin on another beat, the first at {clock(odd[0])}. Listen to click.wav there: "
              "a beat may be missing or too many, or the song has a bar of another length")
    return beats[offset:]


def new(args):
    folder = args.folder
    if (folder / "song.json").exists():
        sys.exit(f"{folder / 'song.json'} exists already")
    sound = read_audio(args.audio)
    length = len(sound) / RATE
    (folder / "audio").mkdir(parents=True, exist_ok=True)
    audio = folder / "audio" / "song.wav"  # an mp3 would begin a little earlier or later, depending on what reads it
    sf.write(audio, sound, RATE, subtype="PCM_16")
    if args.bpm:
        beats = np.arange(args.first, length, 60 / args.bpm)
    else:
        beats = find_beats(audio, args.per_bar)
    bars = (len(beats) - 1) // args.per_bar
    if bars < 4:
        sys.exit("That is too short: it needs 4 bars at least")
    beats = [round(float(b), 3) for b in beats[:bars * args.per_bar + 1]]
    last = beats[-1 - args.per_bar]  # the last bar line, from where it starts over
    rows = ",\n    ".join(", ".join(f"{b:g}" for b in beats[i:i + 16]) for i in range(0, len(beats), 16))
    text = f"""{{
  "format": 3,
  "title": {json.dumps(folder.resolve().name, ensure_ascii=False)},
  "length": {int(length * 1000) / 1000:g},
  "beatsPerBar": {args.per_bar},
  "beats": [
    {rows}
  ],
  "tracks": {{ "main": {{ "file": "audio/song.wav" }} }},
  // Split the song into its parts, and say which intensities each of them fits
  "parts": [
    {{ "from": {beats[0]:g}, "name": "All of it", "intensity": [0, 100] }}
  ],
  // Replace this one with better ones: song.py jumps
  "jumps": [
    {{ "from": {last:g}, "to": {beats[0]:g}, "untested": true }}
  ],
  "starts": [{{ "at": {beats[0]:g} }}],
  // Pick something that sounds final
  "endings": [{{ "on": "end", "parts": [[{last:g}, {beats[-1]:g}]], "ring": 1 }}],
  "leave": {last:g}
}}
"""
    (folder / "song.json").write_text(text, encoding="utf-8", newline="\n")
    print(f"{folder / 'song.json'}: {bars} bars from {clock(beats[0])} to {clock(beats[-1])}, about {60 / np.median(np.diff(beats)):.1f} BPM\n"
          "Next: song.py click, and check by ear that every click is on the beat")


# ---- click

def click(args):
    song = read_song(args.folder)
    sound = read_main(args.folder, song) * 0.6
    time = np.arange(RATE // 25) / RATE
    for i, beat in enumerate(song["beats"][:-1]):
        tone = 0.5 * np.sin(2 * np.pi * (1760 if i % song["beatsPerBar"] == 0 else 880) * time) * np.exp(-time * 90)
        at = round(beat * RATE)
        part = sound[at:at + len(tone)]
        part += tone[:len(part), None].astype("float32")
    write(args.folder / "click.wav", sound)
    print(args.folder / "click.wav")


def write(file, sound):
    sf.write(file, np.clip(sound, -1, 1), RATE, subtype="PCM_16")


# ---- jumps

class Loudness:
    """Roughly how loud it sounds: lows count less and highs more."""
    def __init__(self, sound):
        heard = sosfilt(butter(2, 60, "highpass", fs=RATE, output="sos"), sound, axis=0)
        heard = heard + 0.58 * sosfilt(butter(1, 1500, "highpass", fs=RATE, output="sos"), heard, axis=0)
        self.sum = np.concatenate([[0], np.cumsum((heard ** 2).mean(1), dtype=float)])

    def of(self, start, end):
        a, b = (int(np.clip(t * RATE, 0, len(self.sum) - 1)) for t in (start, end))
        return 10 * np.log10((self.sum[b] - self.sum[a]) / max(1, b - a) + 1e-9)

    def gain(self, beats, u, v):
        """How many dB louder the song is after a jump from beat u to v than before it."""
        sizes = [k for k in (4, 8) if u - k >= 0 and v + k < len(beats)]
        if not sizes:
            return 0.0
        gain = np.mean([self.of(beats[v], beats[v + k]) - self.of(beats[u - k], beats[u]) for k in sizes])
        return round(float(np.clip(gain, -MOST_GAIN, MOST_GAIN)), 1) + 0.0  # never -0


def describe(sound, beats):
    """Two rows of numbers for every beat: its notes, and its rhythm and tone. Both without how loud it is."""
    f, t, z = stft(sound.mean(1), RATE, nperseg=4096, noverlap=3072)
    power = abs(z) ** 2
    pitch = (f > 80) & (f < 5000)
    note = np.round(12 * np.log2(f[pitch] / 440)).astype(int) % 12
    chroma = np.array([np.sqrt(power[pitch][note == n]).sum(0) for n in range(12)])
    edges = np.geomspace(40, 16000, 25)
    bands = np.array([power[(f >= a) & (f < b)].sum(0) if ((f >= a) & (f < b)).any() else np.zeros(len(t)) for a, b in zip(edges, edges[1:])])
    bands = np.log10(bands + 1e-7)
    notes, tones = [], []
    for start, end in zip(beats, beats[1:]):
        quarters = [np.abs(t - (start + (end - start) * (q + 0.5) / 4)).argmin() for q in range(4)]
        inside = slice(quarters[0], quarters[-1] + 1)
        notes.append(chroma[:, inside].mean(1))
        tones.append(bands[:, quarters].ravel())
    out = []
    for rows in (np.array(notes), np.array(tones)):
        rows = rows - rows.mean(1, keepdims=True)
        rows = rows - rows.mean(0)  # what is the same all through the song says nothing
        out.append(rows / (np.linalg.norm(rows, axis=1, keepdims=True) + 1e-9))
    return out


def likeness(sound, beats, around=8):
    """Of every two beats: how alike the beats before them and those from them on are, from -1 to 1."""
    notes, tones = describe(sound, beats)
    alike = (notes @ notes.T + tones @ tones.T) / 2
    count = len(alike)
    total, seen = np.zeros((count, count)), np.zeros((count, count))
    for k in range(-around, around):
        a, b = max(0, -k), min(count, count - k)
        total[a:b, a:b] += alike[a + k:b + k, a + k:b + k]
        seen[a:b, a:b] += 1
    return total / seen


def jumps(args):
    song = read_song(args.folder)
    beats, per_bar = song["beats"], song["beatsPerBar"]
    sound = read_main(args.folder, song)
    alike, loud = likeness(sound, beats), Loudness(sound)
    place = per_bar * song.get("barsPerRound", 1)  # the same place of the chord round
    leave = song["leave"]
    known = [(int(np.argmin(abs(np.array(beats) - j["from"]))), int(np.argmin(abs(np.array(beats) - j["to"])))) for j in song["jumps"] if not j.get("untested")]
    within = lambda time, limits: limits is None or limits[0] <= time <= limits[1]
    found = []
    for u in range(per_bar, len(alike)):
        for v in range(u % place, len(alike), place):
            if abs(u - v) >= 2 * per_bar and beats[u] <= leave and beats[v] < leave and within(beats[u], args.leaving) and within(beats[v], args.landing):
                found.append((alike[u, v], u, v))
    found.sort(reverse=True)
    taken = []
    for score, u, v in found:
        if len(taken) == args.count:
            break
        if all(abs(u - a) >= per_bar or abs(v - b) >= per_bar for a, b in known + [(a, b) for _, a, b in taken]):
            taken.append((score, u, v))
    for score, u, v in taken:
        print(f'    {{ "from": {beats[u]:g}, "to": {beats[v]:g}, "gain": {loud.gain(beats, u, v):g}, "untested": true }}, // {clock(beats[u])} to {clock(beats[v])}, {100 * score:.0f} % alike')
    print("\nThese only sound alike on both sides. Whether a jump is good, only your ears can tell: add some to song.json, then song.py listen", file=sys.stderr)


# ---- listen

def listen(args):
    song = read_song(args.folder)
    beats, sound = np.array(song["beats"]), read_main(args.folder, song)
    loud, exact = Loudness(sound), {e[0]: e for e in song.get("exact", [])}
    folder = args.folder / "previews"
    folder.mkdir(exist_ok=True)
    for jump in song["jumps"]:
        if args.untested and not jump.get("untested"):
            continue
        start, end = jump["from"], jump["to"]
        leave = round(jump.get("leave", exact.get(start, (0, start))[1]) * RATE)
        land = round(jump.get("land", exact.get(end, (0, 0, end))[2]) * RATE)
        half = CUT // 2
        fade = np.sin(np.pi / 2 * np.arange(CUT) / CUT)[:, None]
        before = sound[max(0, leave - BEFORE * RATE):leave - half + CUT].copy()
        after = sound[max(0, land - half):land + AFTER * RATE].copy()
        time = np.arange(len(after)) / RATE
        gain = float(np.clip(-jump.get("gain", 0), -MOST_GAIN, MOST_GAIN))
        after *= 10 ** (gain * np.clip(1 - (time - GAIN_FOR) / GAIN_BACK, 0, 1) / 20)[:, None]
        before[-CUT:] *= fade[::-1]
        after[:CUT] *= fade
        out = np.zeros((len(before) - CUT + len(after), 2))
        out[:len(before)] += before
        out[len(before) - CUT:] += after
        file = folder / f"{start:.2f} to {end:.2f}.wav"
        write(file, out)
        note = "" if "gain" in jump else f', "gain": {loud.gain(beats, int(np.argmin(abs(beats - start))), int(np.argmin(abs(beats - end)))):g} would even out the volume'
        print(f"{file.name}, the jump is at {(len(before) - CUT + half) / RATE:.2f} s{note}")


# ---- pack

def pack(args):
    song = read_song(args.folder)
    name = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "", song["title"]).strip(" .") or "song"
    file = args.zip or args.folder.resolve().parent / f"{name}.zip"
    sounds = sorted({t["file"] for t in song["tracks"].values()})
    missing = [s for s in sounds if not (args.folder / s).is_file()]
    if missing:
        sys.exit(f"Not there: {', '.join(missing)}")
    with zipfile.ZipFile(file, "w", zipfile.ZIP_DEFLATED) as zip:
        for path in ["song.json", *sounds]:
            zip.write(args.folder / path, path)
    print(f"{file}\nImport it in Settings > Music, which also checks all of it")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(required=True, metavar="command")

    def command(run, help):
        c = commands.add_parser(run.__name__, help=help)
        c.set_defaults(run=run)
        return c

    c = command(new, "make a folder with the audio and a first song.json")
    c.add_argument("audio", type=Path)
    c.add_argument("folder", type=Path)
    c.add_argument("--bpm", type=float, help="the tempo, if it never changes")
    c.add_argument("--first", type=float, default=0, help="with --bpm: the time of the first beat of a bar, in seconds")
    c.add_argument("--per-bar", type=int, default=4, help="beats per bar")
    command(click, "write the song with a click on every beat").add_argument("folder", type=Path)
    c = command(jumps, "suggest jumps")
    c.add_argument("folder", type=Path)
    c.add_argument("--from", dest="leaving", type=float, nargs=2, metavar=("A", "B"), help="only jumps that leave between these times, in seconds")
    c.add_argument("--to", dest="landing", type=float, nargs=2, metavar=("A", "B"), help="only jumps that land between these times")
    c.add_argument("--count", type=int, default=20)
    c = command(listen, "write a preview of every jump")
    c.add_argument("folder", type=Path)
    c.add_argument("--untested", action="store_true", help="only of those marked as untested")
    c = command(pack, "make the zip")
    c.add_argument("folder", type=Path)
    c.add_argument("zip", type=Path, nargs="?")
    args = parser.parse_args()
    args.run(args)


if __name__ == "__main__":
    main()
