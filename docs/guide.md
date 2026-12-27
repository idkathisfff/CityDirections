# City Directions player guide

City Directions is a local navigation mod for the Steam build **1.7.0f1**. It draws the trip on the streets of the normal 3D city and opens a separate, expandable overview. All positions, roads, traffic and route choices come from the running simulation. The mod needs no map service, account or API key.

## Compare routes and save trips · 0.8.1

1. Choose a route and click **Why this route?** to inspect its timing. Compare the selected path with the other verified option. The map can show one path at a time or both. A similar street name alone does not establish that two paths match.
2. Use **Saved** to name a trip or save either endpoint as a place. **Also save reverse** checks the return direction independently. Save up to 10 trips and 20 places in the current city session. They survive closing Directions and are cleared when you leave or reload the city.
3. After construction, open **Saved → Check all**. The original timing and geometry stay frozen. Open a row to compare times, changes of route and any unavailable connections. The dashed path is the baseline. The solid path is the new result. **Replace baseline** is explicit and the latest replacement can be undone. The check compares the chosen original route with the best matching option found now. A different traffic or departure snapshot can also change the estimate.

## Departures and transfers · 0.8.2

Open **Departures & transfers** from a regular transit route or its journey details. Expand a ride for upcoming vehicles, observed passenger counts, spacing and the effect of missing that ride. Select a transfer walk to see the actual pedestrian path between stops. **Track this trip** watches matching vehicles while the panel stays open. **Inspect traveller** also allows tracking of an existing traveller's remaining path.

**Leave later** and **Arrive by** use simulation minutes from the snapshot. The familiar travel estimate appears first. Boarding checks use simulation time. For arrival deadlines the planner checks known departures from latest to earliest and runs each chain forward. A departure with an unknown connection cannot establish a deadline. Future traffic, delays, seat availability and actual boarding remain uncertain. Refresh to take another snapshot.

## Route options · 0.9

- **Via** in Drive adds a road to pass through. Drag its number to move it. A new search starts on release. A through point adds no scheduled stop.
- **Stops** adds up to three ordered visits to the current mode. Click the map, adjust time at each stop and reorder with the arrows. **Undo** reverses an edit. **Original trip** closes the draft and returns to your original pins. The draft is a planning preview. Saved trips use the regular planner selection.
- **Park & ride** in Drive lets you choose a real parking facility, adjust the parking allowance and continue by transit or on foot. The next departure is checked after driving, parking and reaching the stop. The estimate links access at the facility. It cannot confirm a vacancy, internal walking route or parking fee.
- **Transit** limits total walking, individual walks and transfers. Choose service types, exclude a line or prioritize direct rides. Apply to search again. If no match appears, try wider limits or **Reset**. A failed candidate search does not prove that no such trip exists.

## Explore stations and walking access

The 0.7.9 railway controls and the 0.8.0 walking map both work without choosing a trip.

1. In the map, turn on **Layers → Railways**. Toggle trains, subways and trams separately. Click a line badge to focus it. Select a second badge to compare the two. If several lines share a track, click that section to choose a line. **Clear railway focus** restores the network. The independent Transit stops and Places layers can still show stations.
2. Click a station marker and choose **Explore** beside the service list. A single marker may contain multiple stops. Select the station entrance or a line and next stop. A nearby platform may have its own entrance. The map highlights the selected point. Use Back to leave the original trip unchanged.
3. To plan an ordinary trip, choose **Start here** or **End here**. Selecting a platform from Drive or Cycle offers **Start transit** or **End transit**. This chooses the platform as an endpoint. It does not require riding that service.
4. Choose **Walking access**, then **To station** or **From station**. Green, blue and purple show successive five-minute bands. The total is cumulative. Click a band to set the time limit without rechecking every walk. Click a coloured building to see its path, walking time and distance. To investigate a detour, zoom in and click the footprint of a checked building outside the limit. Its path stays visible if you change the limit.
5. **Cancel** stops a pending search. **Back** returns to the station. Use the refresh icon to recalculate after changing streets or stops.

The walking map checks up to 2,048 nearby building centres within 1.4 km of the selected access point. Results arrive gradually, starting with nearby buildings. The geometry and walking times use the same pedestrian network as the regular Walk planner. Grey means the check could not verify a walk. An uncoloured building may be outside the selected limit, pending or outside the sample. Results describe access to lots, not population or jobs. Counts are a snapshot. Large campuses may have entrances well away from their centres.

## Plan a trip

1. Load a city and click the **route and pin icon** beside the info views in the upper-left toolbar. The city map opens immediately. You can pan, zoom and explore before setting either pin.
2. Click either field to set a pin. **All** accepts buildings, stations and streets. Choose **Buildings & stations** to pick a building in the 3D city or click its footprint on the map. Choose **Roads** to reach a street behind or beside it. The target icon accepts an object you have selected in the game. Right-click cancels pin placement.
3. Choose **Drive**, **Transit**, **Walk** or **Cycle**. Estimates appear below all four modes once both pins are set. An ellipsis means the search is in progress. A dash means no usable trip was found for that mode. The selected mode shows the chosen route's time, while other modes show the first suggestion. The opposing arrows reverse the trip. Each direction is calculated separately, so one-way streets can change the return journey.
4. Click a route card, its line in the overview or a white time label in the city. The blue path is selected. Gray lines are alternatives. Orange and red mark slower sections when Flow or Both is active. **Fit route** frames all the choices together in the city. Select **More routes** under the map to look for other ways between the same pins. The current choice remains available throughout the search. **Fewer routes** returns to a shorter list and keeps your selection. You can reopen the longer list immediately. Recalculate for a fresh search.
5. Open **Steps** to inspect a turn. Use the arrows above the list to see later directions. **Preview** moves the camera along the route and turns with the road. Use the folded map icon in the green bar to see your position in the overview. Pause, jump between turns, or use **Exit** to restore the previous camera position, angle and zoom. The preview is accelerated. It does not drive a vehicle.
6. Use the circular arrow to recalculate after road changes or to find a new route around a queue. Use the toolbar icon or the minus button to minimize. A small dot marks the minimized panel. Hover for time and distance, then click to restore. During a preview the icon returns to the planner. The close button clears the trip.

## Read the two times

The large number on each route is the familiar travel estimate based on posted speeds. Select a drive or transit journey to see **Simulation** below the route choices. This second estimate predicts elapsed simulation time at 60 ticks per second. Vehicles cover ground faster in the simulation than the speed signs imply. Waiting, walking and boarding have their own timings, so the entire trip does not scale by a fixed factor.

Use the simulation figure to compare with a vehicle in the running city. It stays independent of frame rate, pauses and fast-forward. The approximate city-clock duration uses the stock day length of 262,144 ticks. Time-changing mods can affect that conversion. The theoretical view shows the clear and usual simulation times together for the selected path.

For a normal drive, the line under **Simulation** shows the time on clear roads and the added traffic delay for that exact route. The two parts round independently. The theoretical search can choose a different path, so its distance, clear time and usual estimate can differ from this breakdown.

## Compare a theoretical best route

Choose **Drive** or **Transit** and set your pins. Select **Theoretical best route** under the map. The mod runs a separate search, so a connection with a long wait or a congested road can win even if it was missing from the suggested trips. The result replaces the normal choices on the map and in the 3D city. **Usual estimate** shows how long that same route would ordinarily take. **Back** restores your previous route selection and list. **Cancel** ends an unfinished search.

- **Drive** assumes clear roads and green lights. The model starts and finishes at rest. It slows for corners, roundabouts and yield signs, brakes before a lower speed limit and stops at stop signs. The card shows the estimated average speed. The same path under **Usual estimate** uses the game’s traffic slowdown. Both estimates exclude parking.
- **Transit** assumes an active service is ready each time you board, including at transfers. Buses use clear-road travel times. Trams follow the vehicle and track limits, including braking before each passenger stop. Walking to stops, changing platforms on foot and stopping at intermediate stations still take time. Live departure clocks continue to show the actual service.
- A transfer has to earn its place. Compared with the same trip with one fewer change, the first change must save more than 2 minutes, the second more than 3, the third more than 5 and the fourth more than 8. A two-change option therefore has to beat a direct ride by more than 5 minutes. Ties favour the simpler trip. These thresholds only affect which route wins. The displayed duration still counts just the movement and intermediate stops.
- If the search finds any verified connection with at most four changes, it rules out longer chains. If all connections need more than four, it picks the fewest changes it could verify and explains why. Among trips with that many changes, the quickest one wins.
- **In motion** sorts ordinary trips by walking and riding time. **Theoretical best route** also checks other connections and recalculates road times. The search has limits and can miss a better trip. Recalculate after changing roads or lines.

## Explore the overview

- **Drag** to pan even at the initial scale. Use the wheel to zoom toward the pointer, double-click to zoom in, or use **+** and **−**. Hold **Shift** while scrolling over the small map to scroll the planner. Use the map’s target button to fit the city or all the routes again.
- The corners button opens a separate, north-up overview. Use **Maximize overview** in its title bar for a full-screen map and **Restore overview size** to return. Your custom centre and zoom survive resizing and switching between map sizes. The main city camera stays independent.
- With the map focused, the arrow keys pan, **Shift** speeds up panning and **0** or **Home** fits the trip. **Escape** dismisses a point or the layer menu.
- **Layers → Terrain** adds soft relief based on your city’s ground elevations. It starts off. Select a point on the map to see an approximate height in metres relative to sea level. On bridges or over water, this measures the ground underneath. **Contour lines** appears when Terrain is on. Enable it to see equal-height lines and their interval. The expanded overview also labels major contours where there is room.
- The terrain layer samples the city over several updates. It can take a moment to appear, particularly at low frame rates. Nearby views reuse these samples. Turn Terrain off and on after terraforming to refresh them. The standard map remains available if the game has no height data.
- **Layers → Railways** shows passenger trains, subways and trams in their city colours, with line names along the tracks. This works before you choose a destination. The station symbols appear automatically. Coloured rings mark shared stations. The tram icon shows a streetcar in profile.
- **Layers → Transit stops** also shows stops without drawing the railway lines. Close platforms share a marker. Click it to see the name and services, or choose it for your trip. At city scale, stations use small icons only. Zoom in to see names where space allows, then to street level for bus stops and terminals. Stops on your selected journey stay marked.
- Under **Layers**, you can also toggle **Places**, **Street names**, **Building lots** and **Nearby traffic**. **Nearby traffic** starts off before you plan a trip. Turn it on to see traffic flow before choosing a trip. When planning a normal route, hiding nearby traffic leaves the route colours and the 3D overlay in place.
- Even at the widest zoom, the map loads available roads, rail, footpaths and building lots in batches. A large city can take a moment to finish drawing. Zooming within a loaded area reuses its streets and lots. New areas can request more geometry. The map updates names, shoreline detail and optional stop markers separately as needed. Turn off **Building lots** to reduce work in dense cities.
- While planning, click an empty spot, building footprint, station icon or nearby stop and choose **Start here**, **End here** or **In city**. A selected building gets a blue outline and a name or address. Dots connect the building marker to its street access. They indicate the location of the property and add no driving or walking time. An empty spot needs a road within 160 m. Clicking a route or its time label selects it. Use the route cards when trips overlap.

## Read the traffic colours

**Flow** is the default for Drive, Transit and followed trips. The overview shows highways and wide arterials at every scale. Zoom in for collectors and then neighbourhood streets. The key in the expanded map runs from green for free movement through yellow and orange to red for very slow movement. On your selected route the usual route or bus colour stays visible between slow sections.

- **Flow** and **Both** show the distance along the selected drive with slow or very slow flow. A queue near one end of a road only affects that part of the road.
- **Both** also uses thicker lines for higher volumes on nearby streets. A busy motorway can stay green.
- **Volume** uses pale blue through deep indigo and shows how far the drive runs along high-volume roads.
- **Off** hides the overlay. Switching layers does not change the route's travel time.

The map uses the game's recent traffic samples at each end of every road, including shared endpoint colours at junctions. It groups them into four colour bands. The readings refresh about every six seconds while the simulation advances, so they can differ from the cars visible at a particular instant. The 3D city view keeps a lighter overlay of up to 1,800 nearby highlights. The overview and the selected route have no such limit.

## Zoom out farther in the 3D city

Scroll over the city as usual. The normal city camera starts with **3×** its original maximum distance. Open **Directions** and click the magnifying glass with the minus sign in the title bar to choose **Standard**, **2×** or **3×**. **Standard** restores the limit that was in effect when the mod attached. The **+** and **−** buttons inside the expanded route map control that map independently.

Your camera setting stays active when you close Directions. The mod leaves the minimum zoom distance, tile purchasing and special camera controllers alone. It changes the normal controller's range in memory. A different camera mod or an incompatible controller may make the extension unavailable. The original limit is restored on unload if City Directions still owns the setting.

## Move and resize the windows

- Drag the title bar of **Directions** or the expanded **Overview**. In **Preview**, drag the green instruction banner. Each has its own layout. Drag the map itself to pan it.
- If the planner covers the expanded map, use the **Bring overview to front** icon that appears in the planner's title bar.
- Drag the striped lower-right corner to change both dimensions. Drag the right edge to change only the width or the bottom edge to change only the height. The map adjusts as you resize.
- A shorter window keeps the title bar in place. Scroll over the window or drag its scrollbar to reach the rest. Changing only the width leaves automatic height on until you adjust the height.
- Use the small **Reset window** icon in a changed title bar to restore that window's original position and size. This leaves the trip intact. The round arrow recalculates the route.
- The layout survives closing and reopening Directions in the same UI session. If the game UI allows local storage, the mod remembers window positions, sizes and your camera range across launches.
- If a panel rendering error occurs, the mod clears the trip and offers **Reopen directions**. The rest of the game's HUD can stay mounted. Check **Logs\UI.log** for the original error if it recurs.

## Plan a public transit trip

Custom line names appear on the route cards, trip timeline, departures, line map and preview. An unnamed line uses its service type and number, such as **Bus 7**. Renaming a line keeps its number searchable. Open trips check for renames about every four seconds. The directory refreshes about every ten seconds.

1. Open **Directions → Transit**. Choose two locations in the normal 3D city or open **All stops & lines**. Browse nearby stops or search for a stop, line number, custom line name or mode. Choose **Set start** or **Set destination** before picking a stop. The target icon centres the camera there.
2. Select the **clock** beside any stop for a departures board. Check estimated arrivals and departures, the queue, passengers on the next vehicle, and occupancy across the line. You can switch to a service sharing that stop or inspect another platform within 125 m. Distances to nearby platforms are measured in a straight line. Plan a trip to check pedestrian access.
3. Compare up to four initial choices. **More routes** looks farther afield and can show up to twelve journeys. Choose **Fastest**, **Less walking**, **Transfers**, **Fare** or **In motion** to sort and select the best option for that preference. **In motion** compares walking plus riding, which helps you find a shorter journey that has a long predicted wait. The main time on normal trips includes waiting. Each card fits as many line badges as it can beside the travel time. **+2** means two more services are on that trip. Widen the window to reveal them, or select the arrow to see the entire journey.
4. Open **Journey details** and scroll through the full trip with the mouse wheel or the scrollbar. **Fit route**, **Map** and **Preview** stay at the bottom. Select a walk for turn-by-turn directions or a ride for its complete stop list. The back arrow returns to your previous spot in the trip. Times with **+** are measured from departure. Stop numbers follow the whole passenger line, skipping waypoints used only to shape the route.
5. Select a stop on the ride list or a stop ring on the expanded **Map** to see it in 3D. Line colours follow your city. Walks are blue and dotted in the overview. **Preview** follows each leg, with the remaining distance to the next stop and a reminder to get off. Its arrows move between turns, boarding points and intermediate stops.

Open **Ride details** to see how long you will wait. **Wait at stop** starts when you reach the platform and includes boarding until the estimated departure. A bus arriving in 5 seconds and boarding for 3 seconds gives an 8-second wait if you are already there. A longer stop before departure appears separately on the journey timeline.

The green board counts from now. **Planned** marks the departure you can catch if it is among the next three. A vehicle that leaves before you finish walking or is already boarding full can be skipped. The panel explains either case. **Due** with boarding still in progress means the vehicle has reached its scheduled departure and is still taking passengers. Boarding can run late, and a seat is never guaranteed.

**Tram speeds**, **Train speeds** and **Bus speeds** show the ride average, possible peak and vehicle limit. On short runs a vehicle may start braking before reaching that limit. **Boarding now** and an expected vehicle label use a matching departure. **Fleet estimate**, **Line model** and an estimated vehicle label indicate a fallback. The same vehicle is used through every intermediate stop.

Use the circular arrow to recalculate the choices after changing a line, fare or service hours. The selected normal journey and its open departure board update together about every two seconds. Other route times refresh about every six seconds during simulation. Times stay still while paused. The station directory refreshes about every ten seconds.

## Inspect the network before setting pins

The opening Transit panel counts passenger lines, vehicles, riders and waiting passengers. The counts come from line vehicles and stop queues. A passenger changing lines can appear in more than one part of the network over the course of a trip.

- Choose **All stops & lines → Busiest** to rank active stops by passengers waiting. Each direction can have a separate queue. Use the clock to compare the queue with the next vehicle's current load. A vehicle can arrive with fewer riders as passengers get off along the way.
- Open **Lines**, then choose a service. Its full route appears on the overview and in 3D. **Fit line** frames it in the city. Stop numbers follow the complete line in travel order. Select the target to locate a stop, the clock for arrivals, or the name to set a trip endpoint.
- Vehicle arrows on the line map update roughly every 1.25 seconds. Select an arrow for the vehicle's next stop and current load. Orange indicates that the game reports at least the listed capacity. The target beside the count centres the camera on the vehicle again. Some arrows can overlap, especially where vehicles wait at stations. Expand and zoom the map for a closer look.
- Return to **Trip** to restore the previous journey. The line browser leaves your current pins alone until you choose a new endpoint.

## Find a place

Use the magnifying glass beside either field. Type the street, a house number followed by the street (for example, **12 Elm Street**), a custom building name or the name of a service such as a school or station. The first lookup builds a local list in small batches. Click a suggestion or press Enter to take the first result when indexing is complete. The circular refresh arrow also clears this index after streets are renamed.

Address search uses the house numbers assigned by the game and the buildings connected to matching road segments. Some building types have no accessible frontage or searchable name. You can always pick the relevant street directly.

## Inspect a real trip

Click **Inspect traveller**, zoom in, then click a moving resident or vehicle. Pausing the simulation first can make selection easier. If the game already has a traveller selected, the mod tries that selection directly. **Follow** centres the camera on the traveller and shows the next instruction for a continuous path. **Stop following** restores your previous view. Choose a travel mode to return to the planning pins.

This view reads the remaining path currently held by the simulation. If a resident is riding in a vehicle, that path may extend past the resident's stop. A **Partial path** has missing geometry, so its displayed length covers only the known pieces. The mod does not reconstruct travel before selection. Stationary residents and parked vehicles may have no active path.

## Reading estimates

- Driving uses the clipped length of each lane and its speed limit. The planner uses a generic passenger car capped at 90 km/h, with acceleration of 2.4 m/s² and braking of 3.2 m/s². The car carries speed across lane boundaries and slows for bends. These are modelling choices. The time includes neither parking nor the walk to a front door. The usual estimate includes the game’s reported lane slowdown. Neither mode predicts individual signal phases or queues at a specific future arrival time. Preview playback is accelerated and separate from these estimates.
- A building retains its identity when switching travel modes or reversing a trip. The pin stays on the property. Cars and bicycles use its connected street, while walking and transit prefer a pedestrian lane on the entrance side. Stations can also use their own pedestrian paths or a passenger platform when street access is missing. Select a specific stop in the transit directory to choose a particular platform. The planner reports missing access for the chosen mode.
- Custom station names take priority. An unnamed station includes its street where available. A street search selects a segment near its middle. A pin in an open area snaps to a nearby compatible street or path.
- The initial suggestion is the game's answer for a generic traveller. Drive, Walk and Cycle show up to three initial choices and up to eight after **More routes**. Alternative candidates use different intermediate streets and pass through the same lane on both legs. The mod filters near-duplicates, loops and excessive detours. Short trips and networks with few connections may yield one choice.
- Transit starts with the game's passenger pathfinder and checks additional combinations of active services. It also looks for direct rides using walking access at both ends and the line's actual sequence of stops. A long wait can push a useful direct ride down the list without hiding it. The planner also checks whether staying aboard to a later stop could shorten the final walk. Two options on the same line can appear if one saves at least 125 m of walking, even when both use the same departure. A longer wait can also be worthwhile if it saves 30 seconds of movement. The search has a limited budget, so some viable services may still be absent. A route needs at least one ride. Some stations use a nearby walkable approach when the selected platform has no usable path. The panel flags the fallback.
- Ticket totals add the line fares at each boarding and can include free services. Walks use 1.4 m/s. The planner adds walks, rides and earlier waits in order to predict when you reach each stop. It checks current vehicle positions, targets, departures and service spacing. If the visible vehicles have already passed, a recent departure can anchor an interval estimate. Otherwise it uses the reported average wait or half the service interval. The panel indicates missing data. Timing estimates cannot guarantee a connection.
- Trams, trains, subways and buses accelerate from rest, follow vehicle and lane limits and brake for the next passenger stop. Only intermediate stops add boarding time to a ride. Usual trips retain plausible delays. If a stop has an implausible travel time, the planner uses the remaining measurements, lane speeds, vehicle limits and traffic for that stretch. Bus traffic adds only the slowdown beyond the delay already measured. Theoretical trips drop waits and traffic delays and retain acceleration, braking, bends and intermediate stops.
- For cars and highway buses, the planner checks each directional lane against the road flow on the part you use. A single slow lane on an otherwise flowing road has limited influence. Orange and red stretches can still add substantial delay when the lane is also slow. The estimate uses the same evidence with any traffic overlay selected or hidden. A queue confined to one lane can be underestimated. Ordinary street buses retain their street model, and measured bus runs can still take longer.
- Transit checks connections against the simulation estimate for previous legs. An open door, a full vehicle, or a delay at a platform can still change which trip you catch. See [the stock-city checks](verification.md) for measured errors and limitations.
- The overview shows highways, local streets, rail tracks, footpaths, water, districts and selected landmarks. Parks, hospitals, schools and stations use their lot sizes when available. White areas indicate clusters of buildings. Light green indicates less developed land. Coastlines are sampled and lot rectangles approximate the land occupied by buildings. At wider scales, trip endpoints and line badges take priority when labels compete for space. Missing route geometry stays blank.
- Pins and routes are temporary. They are cleared on close or when loading another city. No resident, vehicle, path component or save file is edited by this mod.
