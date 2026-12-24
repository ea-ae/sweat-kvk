# SweatKVK

A companion app for KovaaK's that reacts to your run while you play.

- **Alerts:** hear a sound when your SPM falls below your best, when you miss, and more. You know how the run is going without
  looking away from your target.
- **Dynamic music:** play a song that gets more intense the better your run goes. You need to add a song yourself.
- **Overlays:** see your SPM live against your best, on your screen or on your stream in OBS.
- **Profiles:** use different alerts for different scenarios.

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

## Overlay

Turn it on in Settings > Overlays and pick a look. It can show over the game, with a keybind to toggle it, and in OBS: copy the URL and
add a **Browser** source with it, 560 wide and 230 high.

## Building

`dotnet publish src/SweatKVK -p:PublishProfile=standalone` with .NET SDK 11.0.101.

## Contributing

This project is vibecoded, so expect some slop in the code. Bug reports and pull requests are welcome.

## License

[GNU AGPL v3.0](LICENSE)
