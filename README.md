# SweatKVK

> Disclaimer: this is a vibecoded slop project.

Plays a sound when your KovaaK's run is going badly (or well), so you don't have to keep peeking at the high score bar.

![The SweatKVK window](docs/screenshot.png)

## Setup

1. Download `SweatKVK.exe` from [Releases](https://github.com/ea-ae/sweat-kvk/releases/latest) and open it.
2. In KovaaK's, turn on session stats and use borderless / windowed fullscreen. The panel has to show both SPM and the
   Session timer. It can be anywhere on the screen and any readable size, and other timers don't matter.
3. Play. The status turns green once it finds your SPM.

The exe isn't signed, so Windows may ask before opening it: click **More info > Run anyway**. You can also
[build it yourself](#building).

English only for now: the app finds your stats by reading the English labels on the session stats panel, using Windows'
built-in text recognition. So KovaaK's and Windows both need to be in English.

## Rules

Each row plays a sound when something happens in your run, for example when SPM drops below 85% of your best. You can
watch SPM, accuracy, misses, kills per second and time to kill. The gear on a row has the rest: repeating, pitch, volume,
or a voice that says whatever you type.

**% of best** compares with your best SPM ever in the scenario you're playing.

## Profiles

Every scenario uses the Default profile until you pick another one for it. Your pick is remembered.

Settings save by themselves and stay when you update. The gear at the top has export and import, and optional keybinds.

It just reads the session stats on your screen and KovaaK's own saved files. It doesn't touch the game.

## Dynamic music

Off by default. Settings > Music can play a song that follows how your run is going. A song is a zip with the audio and the
places to cut it at. None are included, but you can import and export them there, with a password if you like.

Want to make your own? See the [song format](docs/song-format.md).

## Building

`dotnet publish src/SweatKVK -p:PublishProfile=standalone` with .NET SDK 11.0.101.

Releases are built by GitHub from the code you see here. Building the same version yourself gives the identical file, so
you can compare its SHA-256 with the one on the release page. Or check GitHub's signature on it:
`gh attestation verify SweatKVK.exe --repo ea-ae/sweat-kvk`

## License

Copyright (C) 2026 ea-ae. Free software under the [GNU AGPL v3.0](LICENSE): you may use, change and share it, also for money, as long as
everyone who gets or uses your version can have its source too.
