# Build and test City Directions

The mod targets the Windows version of Cities: Skylines II. You'll need an installed game, **Visual Studio Build Tools** with the Roslyn C# compiler, **Node.js** and **PowerShell**. The release was built with the Steam version of the game, 1.7.0f1. The main build and test suite do not need an npm install.

From the root of this repository, set the game path for your installation and run the following in PowerShell.

~~~powershell
$env:CITY_DIRECTIONS_GAME = 'C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II'
.\build.ps1 -GameDirectory $env:CITY_DIRECTIONS_GAME -Test -Package
~~~

If the compiler isn't detected automatically, add `-Compiler` with the absolute path to Roslyn's `csc.exe`. The game directory must contain `Cities2_Data\Managed\Game.dll`.

- The compiler reads game libraries directly from your installation.
- `ui/bundle.cjs` assembles the interface from the UI source files. Only the finished module and stylesheet ship with the compiled mod.
- `-Test` runs local routing, vehicle, timing, station, service and interface tests.
- `-Package` writes `out/CityDirections.zip` with one mod folder and three files. Build artifacts are ignored by Git.
- `-Install` is optional. Close the game first. This replaces the three files in the local mod folder. Avoid installing a local copy alongside a subscription.

## Optional browser tests

These additional checks use Playwright with Chromium. Point `CITY_DIRECTIONS_CHROMIUM` at a local Chromium executable if you need a custom location. Keep `CITY_DIRECTIONS_GAME` set. The tests read the installed game's React runtime and fonts locally. They use sample data and do not launch the game.

~~~powershell
node tests/toolbar.cjs
node tests/languages.cjs
node tests/planner-lifecycle.cjs
node tests/editor-panel.cjs
node tests/connections-panel.cjs
node tests/compare-trips.cjs
node tests/station-access.cjs --fixture
node tests/rail-focus.cjs --browser
~~~

The optional stock replay switches require captures that are excluded here. The [verification notes](verification.md) describe the separate in-game run. See [usage and rights](../NOTICE.md) for the project's source terms.

## Localizing the interface

The UTF-8 tables in `ui/locales` use five tab-separated columns in the order English, Simplified Chinese, Traditional Chinese, Japanese, German. English text is also the lookup key. Use `{0}`, `{1}` and so on for values supplied by the simulation. Keep the same placeholders in every translation, in the order that reads naturally. Boundary spaces are written as `\s`. The bundler validates each row and embeds the tables into the existing UI file.

Keep names and mode identifiers separate from translated labels. The small set of labels generated in C# is checked against the tables by `node tests/localization.mjs`. Use `node tests/languages.cjs` to check live language changes, both panel widths and game fonts. The preview images are written to `out/languages`.
