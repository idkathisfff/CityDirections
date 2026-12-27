<img align="right" src="docs/images/icon.png" width="112" alt="City Directions route symbol">

# City Directions

**A free route planner for Cities: Skylines II**<br>
Windows · Public beta 0.9.2 · Tested on Steam build 1.7.0f1

> **🌐 Available in 5 languages**<br>
> **English** · [简体中文](README.zh-CN.md) · [繁體中文](README.zh-TW.md) · [日本語](README.ja.md) · [Deutsch](README.de.md)<br>
> Automatically follows your game's language settings. Other languages fall back to English.

Would a pedestrian bridge put another block within ten minutes of the station? Would your commuters still catch the bus if their train ran late? Pick two places in your city, follow the route and see where the time goes.

[Player guide](docs/guide.md) · [Build from source](docs/build.md) · [Test results and limitations](docs/verification.md) · [Release notes](CHANGELOG.md)

![The same turn-by-turn directions in four languages](docs/images/05-languages.jpg)

## Try it in your city

![Route choices and an interactive overview of the stock city](docs/images/01-routes.jpg)

1. Click the **route and pin icon** beside the info views in the upper-left toolbar. Click again to minimize or restore the planner. Choose streets, buildings or platforms for your start and destination.
2. Switch between **Drive**, **Transit**, **Walk** and **Cycle**. Select a route to see the directions on city streets or expand the overview to pan and zoom.
3. Open **Why this route?** to compare paths and timing. Use **Saved** before construction, then **Check all** to rerun the same trips. Up to ten trips and twenty places stay available until you leave or reload the city.

## Install one copy

**Paradox Mods** · Look for [City Directions](https://mods.paradoxplaza.com/mods/174610/Windows) in the in-game browser, add it to your active playset and restart the game. If you previously installed a local copy, close the game and move its folder outside the Mods directory first.

**GitHub** · Under Releases, download **CityDirections-v0.9.2.zip** from the release assets. GitHub's automatic source archives are for development. Close the game and extract the single `CityDirections` folder into the folder below.

~~~text
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods
~~~

Check that all three files sit in the same folder.

~~~text
Mods/
  CityDirections/
    CityDirections.dll
    CityDirections.mjs
    CityDirections.css
~~~

Start the game with code mods enabled and load a city. To remove the mod, unsubscribe or close the game and move the manual folder outside Mods. Keep your saves where they are.

## Three ways to explore

### Catch a connection

Open **Departures & transfers** on a transit trip. Trace the walk between platforms, compare departures and see how missing a ride changes the final arrival time. **Leave later** and **Arrive by** use simulation minutes from the current snapshot.

![A train and bus connection with the selected transfer and its departure board](docs/images/02-connections.jpg)

### Find the reach of a station

Open **Layers → Railways**. Choose a station, then **Explore → Walking access**. Pick a direction and a 5, 10 or 15 minute limit. Click a checked building to see its actual walking path. The scan checks up to 2,048 nearby buildings and marks unverified results separately.

![Walking access for a train station with buildings grouped by walking time](docs/images/03-walking.jpg)

### Change a route

Under **Route options**, drag a through point, order up to three stops, or combine driving with a walk or transit from a parking facility. Transit preferences let you limit walking and transfers, select service types or exclude a line.

![A driving trip with three ordered stops and individual dwell times](docs/images/04-stops.jpg)

*These images show the interface using data from the bundled city and a sample trip. They contain no personal saves.*

## Before you play

- The main estimate uses familiar travel times. **Simulation** shows the timing used to evaluate connections. Traffic, vehicles, passenger loads and waits can change. The mod cannot verify parking spaces or fees.
- The normal city camera defaults to **3×** extended zoom, including when the panel is closed. Choose **Standard** under the magnifying glass if another mod manages the camera.
- **Windows exit error.** In tests with the bundled city, Windows returned `0xC0000005` when the game closed, even with mods disabled. A save made with City Directions 0.9.2 loaded successfully without the mod. The cause of the exit error is still unknown. [Test details](docs/verification.md#shutdown-and-save-checks)
- The mod reads the local simulation. It adds no analytics, external map service or custom save data. Window layout and camera settings can persist locally.

## Feedback

Bug reports and ideas are welcome in Issues. Please include the game and mod versions, your mode of travel and steps to reproduce the problem. Remove personal information before attaching screenshots or log excerpts.

This is an unofficial hobby project, independent of Paradox Interactive and the game's developers. AI assisted with programming, testing, documentation, localization and release artwork. The mod is free to play and the source is visible for inspection. See [usage and rights](NOTICE.md).
