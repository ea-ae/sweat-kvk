# Song format

This is how you make your own song for SweatKVK's dynamic music.

A song is one zip with the audio and a text file, `song.json`. The text file says how intense each part of the song is, and
where the song can jump from one part to another. SweatKVK does the rest: it watches the run and picks the jumps, so that the
music gets more intense as the run gets better.

Only share audio that you're allowed to share.

## The zip

```
My song.zip
  song.json
  audio/song.mp3
```

- Audio is `.mp3` or `.wav`, directly in `audio/`. A wav has to be stereo, 44.1 kHz, and 16 bit or 32 bit float.
- Import it in Settings > Music. If something is wrong, it tells you what and where.
- To share it, use Export there. You can set a password.

## The tool

[`tools/song.py`](../tools/song.py) does the tedious parts. It needs Python, and the top of the file says what to install.

1. `python song.py new song.mp3 "My song"` makes a folder with the audio, the beats and a first `song.json`.
2. `python song.py click "My song"` writes the song with a click on every beat. Check that they are right.
3. Fill in the parts in `song.json`, as described below.
4. `python song.py jumps "My song"` suggests jumps. With `--from 60 90 --to 120 150` it only looks for those between two places.
5. `python song.py listen "My song"` writes a short preview of every jump, cut like in the app. Throw out the bad ones.
6. `python song.py pack "My song"` makes the zip.

## A complete example

A short song at 120 BPM: a calm verse from 0 to 16 seconds, and a loud chorus from 16 to 32.

```jsonc
{
  "format": 3,
  "title": "My song",
  "length": 33,
  "beatsPerBar": 4,
  "beats": [
    0, 0.5, 1, 1.5, 2, 2.5, 3, 3.5, 4, 4.5, 5, 5.5, 6, 6.5, 7, 7.5,
    8, 8.5, 9, 9.5, 10, 10.5, 11, 11.5, 12, 12.5, 13, 13.5, 14, 14.5, 15, 15.5,
    16, 16.5, 17, 17.5, 18, 18.5, 19, 19.5, 20, 20.5, 21, 21.5, 22, 22.5, 23, 23.5,
    24, 24.5, 25, 25.5, 26, 26.5, 27, 27.5, 28, 28.5, 29, 29.5, 30, 30.5, 31, 31.5,
    32 // the end of the last bar
  ],
  "tracks": { "main": { "file": "audio/song.mp3" } },
  "parts": [
    { "from": 0, "name": "Verse", "intensity": [0, 60] },
    { "from": 16, "name": "Chorus", "intensity": [60, 100] }
  ],
  "jumps": [
    { "from": 14, "to": 2 },  // the verse again
    { "from": 8, "to": 16 },  // up to the chorus
    { "from": 30, "to": 18 }, // the chorus again
    { "from": 24, "to": 4 }   // down to the verse
  ],
  "starts": [{ "at": 0 }],
  "endings": [{ "on": "end", "parts": [[30, 32.5]] }],
  "leave": 30
}
```

All of these fields are required. Everything further down that isn't in this example is optional.

All times are seconds in the main track. Comments and trailing commas are fine. Unknown fields are an error, so that typos
don't go unnoticed.

## Intensity

SweatKVK turns the run into an intensity:

| Intensity | The run |
| --- | --- |
| 0 | far worse than usual |
| about 40 | a typical run for this player |
| 60 | not known, as the scenario was never played before |
| 95 | on pace for a new best |
| above 95 | even better |

For every part of the song you say which intensities it fits, as the lowest and the highest one from 0 to 100:
`"intensity": [50, 75]`. The music goes where the run fits.

- Below the lowest one, the part is too hot: SweatKVK doesn't jump up to it.
- Above the highest one it is too calm, and SweatKVK looks for something hotter. If the highest is 100, nothing is too much for it.
- The ranges can touch, overlap, or be different for every part. Together they should cover 0 to 100.

Something that works well: quiet 0 to 15, verse 15 to 50, chorus 50 to 75, solo 75 to 95, climax 95 to 100. The climax then
means "on pace for a new best".

## Beats

`beats` has the time of every beat, and at the very end the time when the last bar is over. The first beat has to be the first
of a bar, and there have to be whole bars.

At a steady tempo, a beat comes every 60 / BPM seconds. A band that plays without a click drifts, so there you need the real time of
each beat, for example from a beat tracker. Check them by ear, as everything else depends on them.

- `beatsPerBar`: how many beats a bar has.
- `barsPerRound`: after how many bars the chords repeat, counted from the first bar. Only `endBars` uses it. 1 if left out.

Most places have to be on a beat. **Bar lines** are the first beats of bars.

## Parts

Each part begins on a bar line and lasts until the next part. The first one begins at the first beat or before it.

| Field | |
| --- | --- |
| `from` | where it begins |
| `intensity` | which intensities it fits |
| `name` | only for you and the log |
| `noEnd` | `true` if the music should never end here, for example in a build-up |
| `endBars` | the bars of a round on which it can end, such as `[1, 3]`. All of them if left out |
| `peak` | for the grand finale: the bar line of its biggest hit. SweatKVK saves this part for late in a great run, and tries to hit the peak just as the run ends |

## Jumps

A jump goes from one beat to another. The beat at `from` isn't played. The one at `to` plays in its place.

| Field | |
| --- | --- |
| `from`, `to` | two beats, both at the same place of their bars |
| `rating` | how good it sounds, from 0 to 100. 100 if left out. Lower ones are only used if they save enough waiting: 90 is used freely, 75 rarely |
| `leave`, `land` | the exact places to cut, if the band doesn't play right on the beat. At most 0.25 seconds from `from` and `to` |
| `gain` | how many dB louder the song is after the jump, or below 0 if it is quieter. SweatKVK evens that out, then slowly goes back to the song's own volume |
| `most` | how many times in a row it can be taken |
| `untested` | `true` as a note to yourself that you haven't listened to it yet |

What a song needs:

- **A loop for every intensity**, so that it can stay there. Better a long one or several: when the same bit would come a third time
  within 40 seconds, SweatKVK rather goes somewhere else, even if that fits the run less.
- **Ways up and down from many places.** The music can only react at a jump. With one way out every 20 seconds, it can be 20
  seconds late.
- **More than one way** where you can, or you hear the same bit again and again.

What makes a jump sound good:

- Both sides are at the same place of the chord round, not only of the bar.
- The melody has finished its phrase before the jump, and a new one begins after it.
- Drums and bass play in a similar way on both sides.
- If you hear something announce the next part, such as a drum fill or a build-up, that part really comes.

`leave` is the last place where the song can still jump. It never plays past it, except in endings, so there has to be a jump from
there to somewhere earlier.

`limits.beatsBetweenJumps` is how many beats there are at least between two jumps, from 0 to 16. 6 if left out:
`"limits": { "beatsBetweenJumps": 6 }`.

`exact` sets the places to cut for a beat once, for all jumps that don't have their own `leave` and `land`. Each entry is the
beat, the place to leave and the place to land: `"exact": [[8, 7.99, 8.01]]`.

## Starts and restarts

`starts` are the places where the song can begin. With several, they take turns.

| Field | |
| --- | --- |
| `at` | a beat |
| `minRun` | only for runs of at least so many seconds, such as for a long intro |
| `track` | begins on another track, see below |
| `until` | how many seconds it stays on that track at most, while the intensity isn't known yet |

`restart` is for when the player restarts a run: `"restart": { "at": [4], "from": 60 }`. If the music is in a part whose lowest
intensity is `from` or more, it plays the `restart` ending and goes on at one of the bar lines in `at`. In calmer parts, or
without `restart`, it just plays on.

## Endings

| Field | |
| --- | --- |
| `on` | `end` for a normal end, `best` for a new best, `restart` for a restart |
| `intensity` | only for parts whose lowest intensity is in this range, such as `[0, 50]`: from 0 to just below 50. All if left out |
| `parts` | pieces of the song that play one after the other, each with a from and a to |
| `ring` | how many seconds the last sound takes to fade out |
| `volume` | 1 if left out |

The first one that fits is used. If there is none for `best` or `restart`, an `end` one plays. So there has to be one for
`end` without `intensity`.

An ending without `parts` lets the music fade out from where it is: `{ "on": "end", "intensity": [0, 60], "ring": 2.5 }`.

Pick pieces that sound final, such as the last chord of the song.

## More tracks

A song can have versions of itself that play in time with the main track, for example one without drums and bass. SweatKVK can switch
between them on any bar line without a jump, so this is the easiest way to get something calmer.

```jsonc
"tracks": {
  "main": { "file": "audio/song.mp3" },
  "quiet": { "file": "audio/quiet.mp3" }
},
"alternatives": [
  { "track": "quiet", "name": "Quiet verse", "from": 0, "to": 16, "intensity": [0, 30] }
]
```

Each alternative says from which bar line to which one the other track can be used, and which intensities it fits there. The verse on the
main track would then get `[30, 60]`. The main track always has to be called `main`, and there can be 4 tracks.

**`skip`**: an mp3 often begins with a tiny bit of silence that wasn't in the original, usually 1105 or 1729 samples. If your beats
were measured in the original, give that number: `{ "file": "audio/song.mp3", "skip": 1105 }`. If you measured them in the mp3
itself, or use a wav, leave it out.

## About the song

`artist`, `author` (who made this file) and `version` (of this file) are optional texts. `format` is always 3, and only
changes when a new version of SweatKVK needs different files.

## Trying it out

Turn the music on in Settings > Music and play some runs, good ones and bad ones. `%APPDATA%\SweatKVK\music\log.txt` lists every jump
with its time in the run and in the song, so you can find the ones that sounded wrong.

## Limits

| | At most |
| --- | --- |
| Length | 40 minutes, and 37 minutes of sound in all tracks together |
| Beats | 5000 |
| Parts, alternatives | 500 each |
| Jumps | 300 |
| Starts, endings | 50 each |
| `song.json` | 2 MB |
| An mp3 | 200 MB |
| Texts | 100 characters |
