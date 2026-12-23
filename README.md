# SweatKVK

> Disclaimer: this is a vibecoded slop project.

Plays a sound when your KovaaK's run is going badly (or well), so you don't have to keep peeking at the high score bar.

![The SweatKVK window](docs/screenshot.png)

## Setup

1. Download `SweatKVK.exe` from [Releases](https://github.com/ea-ae/sweat-kvk/releases/latest) and open it.
2. In KovaaK's, turn on session stats and use borderless / windowed fullscreen.
3. Play. The status turns green once it finds your SPM.

The exe isn't signed, so Windows may ask before opening it: click **More info > Run anyway**. You can also
[build it yourself](#building).

English only for now: the app finds your stats by reading the English labels on the session stats panel, using Windows'
built-in text recognition. So KovaaK's and Windows both need to be in English.

## How it works

- **Triggers:** each row plays a sound once per run, for example when SPM is below 85% of your best after 15 seconds.
- **% of best:** compares with your best SPM ever in the scenario you're playing.
- **Profiles:** different triggers for different scenarios. Pick one next to the scenario's name and it's remembered.

Settings save by themselves and stay when you update. **Export all**, behind the gear, puts them in one file, for a backup or a friend.

It just reads the session stats on your screen and KovaaK's own saved files. It doesn't touch the game.

## Building

`dotnet publish src/SweatKVK -p:PublishProfile=standalone` with the .NET 11 SDK.
