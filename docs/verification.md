# City Directions verification

## Shutdown and save checks

On Windows with Cities: Skylines II 1.7.0f1, the bundled Lornoston city produced the same exit code with and without City Directions. The test launcher recorded the process status after the game logged `Game terminated successfully`.

| Test setup | Runs returning `0xC0000005` on exit |
|---|---:|
| Published City Directions 0.9.2 enabled | 2 of 2 |
| Modding disabled, confirmed in the game log | 2 of 2 |

These were automated launches with normal close requests. The same imported train asset also reported an error at startup in both setups. No matching Windows crash report identified the cause of the exit error. These results do not establish how often it happens during normal play.

In a separate test, the game finished saving Lornoston with City Directions 0.9.2 enabled and then returned the same exit code. All four entries in the save archive passed their integrity checks. A fresh game process loaded that save successfully with City Directions removed. The city name and population matched.

This check covered one completed local save. It did not test interrupted saves, live autosaves or cloud synchronization.

## Language release 0.9.2

The stock city started in English. A private diagnostic sent Simplified Chinese, Traditional Chinese, Japanese and German through the mod's own language binding while exercising the native toolbar. The labels changed as expected. The diagnostic left the game's settings unchanged. No test hooks are included in the release.

An offline replay with the game's React runtime and fonts exercised driving, directions, transit choices, journey and ride details, route options and transit preferences at the default and minimum widths in five languages. The automated checks cover placeholder consistency, the 916 message entries, fallback, language variants, custom names and localized timing. The language gallery shows an illustrative trip. The translations have not received independent native-speaker review.

## Toolbar release 0.9.1

The stock test found exactly one launcher in the native top-left info row and no centered launcher. At the tested game scale the button measured 53.3 × 53.3 pixels, starting at x 74.7 and y 13.3. The diagnostic invoked the control handlers in the loaded game and checked the panel and minimized indicator after each transition. Windows again returned the previous shutdown error after the mod unloaded.

An offline browser test exercised clicks with the installed React runtime and floating button styles at 1280 × 720, 1920 × 1080 and 2560 × 1600. It checked alignment, the tooltip, route retention, remounting and closing. This was a controlled replay with sample neighbors. Compatibility with every toolbar mod has not been tested.

## Verification for 0.9.0

The public beta targets Windows. Testing used the bundled Lornoston city and Steam game build 1.7.0f1. Results in this document are sample measurements. They do not predict the frame rate or the journey time in another city.

## In the game

Two completed runs passed all three mod test stages. A separate diagnostic build launched the stock city for those checks. Its startup flags, automation and exit routines are excluded from the player package and public build.

| Check | What happened |
| --- | --- |
| Saved journeys | Saved and reopened both directions. Checked that new estimates left the original baseline intact. Replaced the baseline, then restored it with undo. |
| Filter recovery | A tram-only search with no suitable line returned no match. Reset restored the bus journey. |
| Transfer | The planner traced a 243-second walk from train to bus. Missing one train still allowed the same connection. Missing the bus delayed arrival by 64 or 65 simulation seconds across the two samples. |
| Arrival deadline | A start 350 simulation seconds after capture gave an arrival at 1,163 seconds, before the 1,463-second deadline. |
| Ordered stops | Replaced a pending request with three visits. Four legs took 361 seconds. Adding 30, 60 and 90 seconds at the stops brought the total to 541 seconds. |
| Park and ride | An 8.7 km drive, a 90-second parking allowance and onward transit took 1,623 familiar seconds. Onward boarding checks included all previous simulation time. |

These checks exercise routing and time accounting. They do not independently measure real passenger arrivals, future service or vacancy at a parking facility.

## Offline checks

The public build passed the main test suite, including 414 UI checks, 38 editor checks and 18 departure and connection checks. The optional browser tests exercise both compact and expanded panels. Replays checked the correct building IDs, timing breakdowns and map strokes on five editor cases at 1280 × 720 and 1920 × 1080. The clean build reproduced all three tested player files byte for byte in the release environment.

## Open issues

- Both completed test launches logged successful termination and module unload, then Windows returned `0xC0000005`. Earlier builds also showed this behavior. The cause remains unresolved. The game logged an asset initialization error for Fuxing CR400AF during startup. No causal link has been established.
- Extended zoom depends on the game's camera implementation. Select **Standard** if another camera mod conflicts.
- There was no new frame-rate measurement or live autosave test for this beta.

Please share the game and mod versions, selected travel mode and the shortest sequence that reproduces a problem. Remove identifying details from any log excerpt.
