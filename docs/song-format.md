# Make your own song

SweatKVK can play a song that gets more intense when your run gets better. To make that possible, you tell it how intense each part of
the song is, and where it can jump from one part to another. It picks the jumps while you play.

A song is a zip with the audio and one text file, `song.json`.

**Where to look**

- [Steps](#steps): from an mp3 to a working song
- [Example](#example): a complete `song.json`
- [Fields](#fields): what you can write in it
  - [Beats](#beats)
  - [Tracks](#tracks)
  - [Parts](#parts) and [intensity](#intensity)
  - [Jumps](#jumps)
  - [Starts](#starts)
  - [Endings](#endings)
  - [Restart](#restart)
- [Tips](#tips): how to make it sound good
- [Problems](#problems)
- [Limits](#limits)

## Steps

[`tools/song.py`](../tools/song.py) helps with most of this. You need Python, and the top of the file lists what to install.

1. **Create the song.** `python song.py new song.mp3 "My song"` makes a folder with the audio, the beats and a first `song.json`.
2. **Check the beats.** `python song.py click "My song"` writes `click.wav`, with a click on each beat. Listen to all of it.
   Everything else builds on the beats.
3. **Split the song into parts.** In `song.json`, list the [parts](#parts) and how intense they are.
4. **Find jumps.** `python song.py jumps "My song"` prints suggestions. Paste the ones you want to try into `jumps`. To search between two
   parts only, add their times: `--from 60 90 --to 120 150`.
5. **Listen to the jumps.** `python song.py listen "My song"` writes a short preview of each one. Delete those that sound wrong.
6. **Pick an [ending](#endings).**
7. **Pack it.** `python song.py pack "My song"` makes the zip.
8. **Try it.** Import the zip in Settings > Music and play a few runs, good and bad.

To share the song, use Export in Settings > Music. You can set a password. Only share audio that you're allowed to share.

## Example

A 32 second song at 120 BPM, with a calm verse and a loud chorus.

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
    { "from": 0, "name": "Verse", "intensity": [0, 60] },    // bad and normal runs
    { "from": 16, "name": "Chorus", "intensity": [50, 100] } // good runs
  ],
  "jumps": [
    { "from": 14, "to": 2 },  // repeat the verse
    { "from": 8, "to": 16 },  // verse to chorus
    { "from": 30, "to": 18 }, // repeat the chorus
    { "from": 24, "to": 4 }   // chorus to verse
  ],
  "starts": [{ "at": 0 }],
  "endings": [{ "on": "end", "parts": [[30, 32.5]] }],
  "leave": 30
}
```

## Fields

All times are in seconds, measured in the main track. You can use comments and trailing commas.

| Field | Required | What it is |
| --- | --- | --- |
| `format` | yes | `3` |
| `title` | yes | the name of the song |
| `artist`, `author`, `version` | | texts about the song, about who made this file, and which version of it this is |
| `length` | yes | how long the song is |
| `beatsPerBar`, `beats`, `barsPerRound` | first two | [Beats](#beats) |
| `tracks`, `alternatives` | first one | [Tracks](#tracks) |
| `parts` | yes | [Parts](#parts) |
| `jumps`, `leave`, `exact`, `limits` | first two | [Jumps](#jumps) |
| `starts` | yes | [Starts](#starts) |
| `endings` | yes | [Endings](#endings) |
| `restart` | | [Restart](#restart) |

### Beats

| Field | What it is |
| --- | --- |
| `beatsPerBar` | how many beats a bar has |
| `beats` | the time of each beat, and one more time at the end: where the last bar is over |
| `barsPerRound` | after how many bars the chords repeat. Only needed for `endBars` in [parts](#parts) |

The first beat has to be the first one of a bar. The number of beats per bar can't change during the song.

A **bar line** is the first beat of a bar. Some places below have to be on one.

### Tracks

`tracks` lists the audio files. The song itself is always called `main`:

```jsonc
"tracks": { "main": { "file": "audio/song.mp3" } }
```

Files are `.mp3` or `.wav` and sit in the folder `audio` in the zip. A wav has to be stereo, 44.1 kHz, and 16 bit or 32 bit float.

You can add other versions of the song that run in time with it, such as one without drums. SweatKVK can switch to them on any bar line, without a
jump. That makes them an easy way to get a calmer part. `alternatives` says where to use them:

```jsonc
"tracks": {
  "main": { "file": "audio/song.mp3" },
  "quiet": { "file": "audio/quiet.mp3" }
},
"alternatives": [
  { "track": "quiet", "name": "Quiet verse", "from": 0, "to": 16, "intensity": [0, 30] }
]
```

`from` and `to` are bar lines. `intensity` works as in [parts](#parts).

If an mp3 plays slightly later than the file you measured the beats in, set `skip` to the number of extra samples at its start, often 1105:
`{ "file": "audio/song.mp3", "skip": 1105 }`. With the tool you don't need this.

### Parts

A part lasts until the next one begins.

| Field | What it is |
| --- | --- |
| `from` | the bar line where it begins. Required |
| `intensity` | the runs it fits, see below. Required |
| `name` | shown in the log |
| `noEnd` | `true` if the music shouldn't end here, such as in a build-up |
| `endBars` | which bars of a chord round the music can end on, such as `[1, 3]` |
| `peak` | for a grand finale: the bar line of its biggest hit. SweatKVK keeps the part for late in a great run, and tries to land the hit on the end of the run |

#### Intensity

SweatKVK rates your run while you play:

| Intensity | Your run |
| --- | --- |
| 0 | far below your usual |
| 40 | about your usual |
| 60 | your first run in a new scenario |
| 95 | on pace for a new best |
| 100 | above your best |

Each part has a range of intensities that it fits, from the lowest to the highest. `"intensity": [50, 75]` is for runs that are better than usual,
but not close to your best.

- While the run is inside the range, the music can stay in the part.
- When the run leaves the range, SweatKVK looks for a jump to a part that fits better.
- Ranges can overlap. Together they should cover 0 to 100.

A good start for a rock song:

| Part | Intensity |
| --- | --- |
| Quiet | `[0, 15]` |
| Verse | `[15, 50]` |
| Chorus | `[50, 75]` |
| Solo | `[75, 95]` |
| Climax | `[95, 100]` |

### Jumps

At a jump, the music plays up to `from` and goes on at `to`.

| Field | What it is |
| --- | --- |
| `from`, `to` | two beats at the same place in their bars. Required |
| `rating` | how good it sounds, from 0 to 100. SweatKVK uses 90 freely and 75 rarely. 100 if you leave it out |
| `gain` | how many dB louder the song is after the jump, negative if quieter. SweatKVK evens it out. The tool fills this in |
| `leave`, `land` | the exact times to cut at, if the band plays slightly off the beat. Up to 0.25 seconds from `from` and `to` |
| `most` | how many times in a row it can be used |
| `untested` | `true` as a reminder that you haven't listened to it yet |

Three more fields sit next to `jumps`, outside of it:

| Field | What it is |
| --- | --- |
| `leave` | the last beat to jump from. The music never plays past it, except in endings. One of the jumps has to go back from there |
| `limits` | `{ "beatsBetweenJumps": 6 }` is the least number of beats between two jumps, from 0 to 16. 6 if you leave it out |
| `exact` | exact times for a beat, for all jumps that use it: the beat, where to leave and where to land, such as `[[8, 7.99, 8.01]]` |

### Starts

Where the song can begin. If you list several, they take turns.

| Field | What it is |
| --- | --- |
| `at` | a beat. Required |
| `minRun` | only use it for runs of at least this many seconds, such as for a long intro |
| `track` | the [track](#tracks) to begin on. `main` if you leave it out |
| `until` | how many seconds to stay on that track at most, while SweatKVK can't rate the run yet |

### Endings

What plays when the run is over. SweatKVK uses the first one in the list that fits.

| Field | What it is |
| --- | --- |
| `on` | `end` for any run, `best` for a new best, `restart` for a [restart](#restart). Required |
| `parts` | pieces of the song to play one after the other, such as `[[30, 32.5]]`. Without it, the music fades out where it is |
| `ring` | how many seconds the last sound takes to fade out |
| `volume` | 1 is normal |
| `intensity` | only use it after parts whose lowest intensity is in this range. `[0, 50]` means from 0 to just below 50 |

You need at least one with `"on": "end"` and no `intensity`. If nothing fits a new best or a restart, an `end` one plays.

This lets calm parts fade out and ends all others on a final chord:

```jsonc
"endings": [
  { "on": "end", "intensity": [0, 50], "ring": 2.5 },
  { "on": "end", "parts": [[30, 32.5]] }
]
```

### Restart

What happens when you restart a run in the middle. Without it, the music plays on.

```jsonc
"restart": { "at": [4], "from": 60 }
```

| Field | What it is |
| --- | --- |
| `from` | parts whose lowest intensity is this or higher stop with the `restart` ending. In calmer ones the music plays on |
| `at` | the bar lines where it goes on after that ending. If you list several, they take turns |

## Tips

**Give the music enough ways to go.** It can only react at a jump.

- Each intensity needs a loop, so that the music can stay there. SweatKVK avoids playing the same bit three times in 40 seconds, so use long loops or
  several of them.
- Add ways up and down every few seconds. With one every 20 seconds, the music can be 20 seconds late.

**Choose jumps that sound like the band played them.**

- Jump to the same place in the chord round, as well as in the bar.
- Let the melody finish its phrase before the jump, and land where a new one begins.
- Match the drums and bass on both sides.
- Don't jump away right after a drum fill or build-up that announces something.

**End on something final**, such as the last chord of the song.

## Problems

- **The import fails.** The message names the field and what is wrong with it. Misspelled fields count as errors too.
- **A jump sounded wrong.** `%APPDATA%\SweatKVK\music\log.txt` lists the jumps of your runs, with their times in the run and in the song.
- **The music reacts late.** Add more jumps out of the part where it got stuck. The log shows which one that was.

## Limits

| What | At most |
| --- | --- |
| Length | 40 minutes, and 37 minutes for all tracks together |
| Beats | 5000 |
| Parts, alternatives | 500 each |
| Jumps | 300 |
| Starts, endings | 50 each |
| Tracks | 4 |
| `song.json` | 2 MB |
| An mp3 | 200 MB |
| Names and other texts | 100 characters |
