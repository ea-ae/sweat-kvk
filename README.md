# SweatKVK

> Disclaimer: this is a vibecoded slop project.

Plays sounds based on your live KovaaK's stats, such as when your SPM drops below 85% of your best.

![The SweatKVK window](docs/screenshot.png)

## Setup

1. Download `SweatKVK.exe` from [Releases](https://github.com/ea-ae/sweat-kvk/releases/latest) and open it. The exe is unsigned, so
   Windows may warn you: click **More info > Run anyway**.
2. In KovaaK's, use borderless or windowed fullscreen and turn on session stats with SPM and the Session timer.
3. Play. The status turns green once the app finds your SPM.

KovaaK's and Windows both need to be in English, because the app reads the stats panel with Windows' text recognition. It reads
your screen and KovaaK's saved files, and doesn't touch the game.

## Features

- **Rules:** play a sound or a spoken message on SPM, accuracy, misses, kills per second or time to kill. **% of best** compares
  with your best SPM in the current scenario.
- **Profiles:** pick a set of rules per scenario. You can export and import your settings.
- **Dynamic music:** play a song that follows how your run is going. Turn it on in Settings > Music and import a song, as none are
  included. To make your own, see the [song format](docs/song-format.md) and [tools/song.py](tools/song.py).

## Building

With .NET SDK 11.0.101: `dotnet publish src/SweatKVK -p:PublishProfile=standalone`

GitHub builds the releases from this repo. To verify a download, compare its SHA-256 with your own build of the same version, or run
`gh attestation verify SweatKVK.exe --repo ea-ae/sweat-kvk`.

## License

[GNU AGPL v3.0](LICENSE)
