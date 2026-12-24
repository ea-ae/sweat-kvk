# SweatKVK

A companion app for KovaaK's.

- Plays a sound when your run is going badly, or well
- Tracks SPM, accuracy, misses, kills per second and time to kill
- Compares your SPM with your best in each scenario
- Uses your own sounds, or a voice that says what you type
- Keeps separate profiles for different scenarios
- Plays music that follows how your run is going (optional, bring your own song)

It reads your screen and KovaaK's saved files, and doesn't touch the game.

![The SweatKVK window](docs/screenshot.png)

## Setup

1. Download `SweatKVK.exe` from [Releases](https://github.com/ea-ae/sweat-kvk/releases/latest) and open it. If Windows warns you,
   click **More info > Run anyway**.
2. In KovaaK's, use borderless or windowed fullscreen and turn on session stats with SPM and the Session timer.
3. Play. The status turns green once the app finds your SPM.

KovaaK's and Windows both need to be in English.

## Music

Turn it on in Settings > Music and import a song. None are included, but you can [make your own](docs/song-format.md).

## OBS overlay

Off by default. Settings > Overlay turns on a live graph of your SPM, accuracy and PB that only your viewers see. In OBS, add a
**Browser** source with the URL shown there, 560 wide and 230 high. Add `?demo` to the URL to place it without playing.

## Building

`dotnet publish src/SweatKVK -p:PublishProfile=standalone` with .NET SDK 11.0.101.

## Contributing

This project is vibecoded, so expect some slop in the code. Bug reports and pull requests are welcome.

## License

[GNU AGPL v3.0](LICENSE)
