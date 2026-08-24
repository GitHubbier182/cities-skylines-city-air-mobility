# City Air Mobility: Flying Cars & Delivery Drones

Version 1.2.4 has completed focused UAT and its fresh whole-mod appraisal and
is released. The appraisal corrected two
emergency-landing defects. Its primary flight-category controls are
authoritative over active and restored flights as well as new adoption.
Switching a category off immediately displays emergency-landing progress until
the affected flights are grounded and the recordless-airborne audit is clear;
an occupied shutdown touchdown yields its local descent turn and, after three
blocked observations, moves to another validated surface-road margin rather
than hovering indefinitely. Disabled road categories use a visibly accelerated
emergency alignment and descent so a large restored fleet does not spend
minutes draining through ordinary landing speeds. A shutdown diversion always
re-enters alignment from the exact live pose, including when the vehicle was
already descending, and it cannot bypass the ordinary FIFO and complete-body
landing-clearance gate.
All CAM options and per-model flight rules are stored in the current city save,
so another city cannot inherit its enabled/disabled state.
Released version 1.2.3 remains current on Steam Workshop.

City Air Mobility lets eligible private cars, ambulances, police cars, hearses
and optional After Dark prisoner transport rise above traffic, fly directly
across the city and return to ordinary roads near their destinations. The same
vehicle, occupants, load or service records and destination remain together
throughout each journey.

Dedicated delivery drones can carry real matched cargo between city buildings. Imports and exports retain their normal vehicles. The base game or Transfer Manager CE still owns offers, matching and delivery, while City Air Mobility supplies the flight and drone presentation.

## Features

- Private passenger cars can fly longer journeys and resume ordinary road travel after landing.
- Busy passenger destinations can use multiple clear road-margin points five metres to the access/building side of a compatible lane, increasing simultaneous flight capacity without placing touchdown points in live traffic lanes.
- Optional flying ambulances retain their native emergency assignments and remain independent of the passenger-car flight switch and population scheduler; their native-simulation readiness check and dedicated v1.1.1-style fleet discovery both feed the isolated ambulance controller, while hospital returns reserve a clear surface road margin and wait above it at arrival if the touchdown becomes occupied.
- Ambulance adoption, journey identity, flight adapter, landing and handback are isolated from passenger/service population scanning and from cargo drones, preserving short native response and loaded-return readiness windows.
- Optional flying police cars retain their officers, arrests, criminal capacity, emergency state and station returns and remain independent of the passenger-car flight switch.
- Optional flying hearses retain their drivers, corpse load, deathcare assignment and facility returns.
- With After Dark, optional prisoner-transport flights retain their guards, prisoners, prison assignment and station returns; the control is absent without the DLC.
- Service vehicles prefer their exact native access point and may use a collision-clear position up to 24m along the same road so outbound responses and facility returns can both fly.
- CAM Options uses two columns, with cleanly wrapped journey and fleet controls on the left, flight-category controls and action buttons on the right, and Advanced logs isolated in its own Diagnostics panel below them.
- A searchable vehicle flight manager can keep individual models ground-only or hide CAM lifting pods on purpose-built flying assets, including a modal-ownership handoff that restores the same sharp, interactive Options page when closed.
- Dedicated delivery drones use a CAM-balanced fleet of small, medium and large prefab identities, keeping live counts as close to equal thirds as possible with matching bodies and vehicle-summary labels while vanilla retains cargo quantity ownership.
- Airborne cargo drones retain their native bounded selection proxy and ordinary vehicle panel, while vanilla's transition classification keeps their spawned identities out of road-traffic collision checks until touchdown.
- Each procedural drone body exists only while its exact native vehicle is currently rendered; camera culling, delivery, unspawn and slot reuse retire stale bodies instead of leaving a frozen visual copy behind.
- Dedicated cargo creation, flight, landing, continuation and native delivery run only through the cargo controller and never through road-population or ambulance management.
- Cargo target selection retains the released v1 direction and a bounded compatible road-margin fallback for building access points that reject both native direction interpretations, without weakening terrain, building, occupancy or landing-reservation checks.
- A selected drone's description reports the one currently assigned delivery, or zero while native matching has not assigned its next destination; a targetless drone reports `Awaiting instruction`.
- Delivery drones serve only internal city-to-city freight; outside connections keep their normal import and export vehicles.
- Cargo drones have no CAM maximum-distance ceiling, search multiple collision-clear launch columns and descend to their own reserved native road-access point or clear position a short distance along the same road.
- Passenger cars, ambulances, police cars, hearses and prisoner transport have no CAM maximum-distance ceiling, and minimum eligibility uses each vehicle's already-planned road journey rather than its shorter direct flight chord.
- CAM prevents its drones from racing one another to the same destination without changing native targets; the native cargo callback alone decides delivery, remaining load and any following assignment.
- A delivery target that is not currently safe to reach leaves the dedicated drone unspawned for a later safe flight or ordinary native reassignment rather than exposing it to road movement.
- Once native matching assigns their next destination, loaded drones waiting at touchdown receive take-off priority over fresh drone departures.
- After native delivery, an empty dedicated drone in vanilla `GoingBack` state may fly from the exact touchdown to its source; the native cargo AI remains responsible for source arrival and release.
- Direct air routes include terrain, building and nearby-aircraft clearance.
- Cars, ambulances, police cars, hearses, prisoner transport and cargo drones are held at their exact validated launch point through initialization, then rise at the same controlled vertical rate used for landing before beginning horizontal cruise.
- Established horizontal flight uses the 150 km/h cruise profile even when the native helicopter state publishes no explicit `Flying` flag.
- Vehicles bank subtly into yaw changes, using vanilla's smoothed turn rate with an eight-degree visual cap while keeping pitch and flight steering level.
- Once a vehicle finishes its initial vertical take-off, later native helicopter phase changes cannot pull it back to its launch point.
- Saving and reloading uses an authoritative v17 manifest for every active passenger, emergency-service, hearse, prisoner-transport and cargo-drone flight. Ambulance journey tokens have their own controller section, exact cruise and take-off phases continue toward the saved destination, landing phases resume their saved FIFO arrival ticket, stable local queue anchor, safe approach, high clearance hold or vertical descent, road vehicles retain their bounded alternate-touchdown history, and a primary-control shutdown landing retains its distinct accelerated, clearance-managed reason. A missing runtime-only cargo carrier is recreated at its saved airborne position with the same logical shipment before its transaction and reservations bind; older supported manifests retain their bounded migrations without changing identity or assignment.
- Pending saved flights receive three priority reconciliation attempts before any new passenger, service, hearse or cargo-drone take-off; unmatched stale records are retired without blocking fresh flights indefinitely.
- After saved-flight reconciliation and before new take-offs, startup sanitation grounds only a supported spawned road vehicle that has no CAM record, remains at least eight metres above terrain and is not within six metres of a compatible road. The exact vehicle, occupants/load, assignment, source and target are preserved and its concrete vanilla AI owns the continuation.
- CAM ownership ends on the first grounded frame: the same concrete vanilla road AI receives one request through its own native continuation method and immediately resumes with the exact vehicle, occupants/load and assignment. After a native ambulance/hearse pickup, vanilla again owns the next road-path attempt. If it is rejected synchronously or fails asynchronously, CAM preserves the exact stopped vehicle through vanilla's remaining staff/load interaction and starts the unchanged source or matched-target flight only after native `CanLeave` publishes `Leaving`; it does not retry the road path, imitate pickup, release staff or take off early.
- A managed passenger whose native driver destination becomes empty commits to its existing reserved safe terminal instead of remaining airborne as `Confused`; touchdown still ends CAM ownership immediately.
- A hearse return may normalize the missing `GoingBack` helicopter input only after native pickup publishes `Leaving`, for one immediate flight-initialization attempt. Failure restores its exact original flags and leaves the road return vanilla.
- Lifecycle failures are contained to the exact vehicle: unsafe journeys never take off, airborne vehicles descend to their validated touchdown before handback, and one native refusal, release or delivery exception cannot disable later unrelated flights.
- Ambulances begin flights only after native building entry, patient exchange and departure states have finished; optional advanced lifecycle diagnostics can report the same ambulance or hearse picking up, beginning its return, reaching its source and unloading without changing those vanilla-owned results.
- Advanced diagnostics are available through a default-off switch in their own Diagnostics panel; ordinary play retains concise activation, compatibility and failure logging while detailed per-flight, scheduler, shared scan-manager, lifecycle, persistence and rendering evidence is written only when requested, and enabling Advanced logs in any registered ScratchyBald scan participant enables the shared manager's routine diagnostics for all participants.
- CAM Options always exposes its flight-statistics button so the game's cached Options page can resolve the live level when clicked; in a running city it reports session starts plus a simulation-thread snapshot of physically airborne vehicles, including flying/in-service service totals and small, medium and large cargo drones.
- Flight-statistics requests are single-flight and level-scoped, so repeated clicks cannot build a queue and an old city's result cannot appear after unload or in the next city.
- A road vehicle approaching an occupied touchdown waits at least twelve metres above the surface, retries at bounded intervals across compatible nearby lanes and both road margins, and may adopt up to three fully validated alternatives; each replacement uses an eased maximum 10-unit-per-second approach and a slower turn instead of darting to the new point before vanilla continues the unchanged journey.
- Only one CAM vehicle may enter the final descent within a local 24-metre landing area; if traffic enters after descent begins, the exact vehicle climbs back to the safe holding band instead of hovering in the carriageway, then releases that local descent turn while it waits safely above its reserved endpoint.
- Cargo drones take off and land more smoothly, avoid occupied landing areas and can make a small final adjustment when traffic blocks delivery.
- Air-traffic and touchdown checks observe both native small- and large-vehicle grids.
- Controlled approach begins from the current live simulation position, so an old interpolation sample cannot pull a vehicle back toward take-off at the landing transition.
- Controlled landing frames publish per-frame velocity independently from elapsed position displacement, preventing a busy alternative approach from lunging between simulation samples.
- Passenger, service and cargo flights register before landing movement, hover at their current airborne position while blocked and receive local clearance in persistent arrival order.
- Native helicopter arrival starts the final surface descent rather than releasing a road vehicle early; CAM hands back only after the exact frame reaches the validated ground anchor and replaces stale aerial targets with that grounded frame.
- Authoritative landings retain vanilla vehicle-grid synchronization under high drone volumes.
- Visible lift pods, animated cyan fins and distinct cargo-drone bodies.
- Configurable flying-car share from 1% to 100%.
- Configurable cargo-drone limit from 1 to 1,000.
- Configurable passenger-car planned-road-journey minimum from 500m to 5km; ambulances, police cars, hearses and prisoner transport independently fly eligible planned road journeys from 250m.
- Passenger-car, ambulance, police, hearse, optional prisoner-transport and cargo-drone flight permissions are independent and authoritative. Disabling a road-vehicle category diverts every active or restored flight in that category to the nearest compatible surface-supported road margin that already satisfies the final vanilla-handback contract; an elevated or otherwise unsupported lane point is never committed as a shutdown landing. Cargo flights already underway or restored finish only their current native destination and retire after that delivery or source return; grounded drones retire immediately, and no new substitution, collection or continuation begins while cargo is off. Every adoption and continuation path rechecks the primary category control before take-off.
- Active road/service and cargo-drone fleet passes alternate through the process-wide Scratchy's Scan Manager as persistent cooperative requests under its fixed time budget. Each atomic step observes bounded identities and candidates, begins at most eight service flights or one passenger flight, and continues passenger adoption through the complete live configured deficit instead of stopping after 128; service work retains first priority.
- If the shared scan broker itself fails, CAM settles each outstanding request exactly once and resumes that same stateful scan through its local scheduler instead of leaving all later fleet discovery blocked behind a stale pending count.

## Requirements

- Harmony 2.2.2-0 (Mod Dependency), Steam Workshop item `2040656402`.
- No DLC or external vehicle assets are required for the base features; After Dark adds the optional prisoner-transport category.

## Compatibility

- More Vehicles Renewed, including its expanded 65,536 vehicle capacity.
- Transfer Manager CE cargo matching.
- Vehicle Wealthizer Revisited passenger-car selection.

CAM's per-model flight and pod rules work independently and do not require Vehicle Wealthizer Revisited.

## Current Scope

Version 1.2.4 retains the v1.2.3 private passenger cars, ambulances, police cars, hearses,
optional After Dark prisoner transport and dedicated delivery drones in three
cargo-scaled physical sizes. Air-traffic rules, launch pads and other vehicle
classes are not included yet.

## Support

Report player issues through the [public bug report form](https://github.com/GitHubbier182/scratchys-cities-skylines-mod-support/issues/new?template=bug_report.yml). Include the city context, `Player.log` or `output_log.txt`, and any `[CityAirMobility]` lines.

## Public Source

This repository is the clean public source snapshot for City Air Mobility:

https://github.com/GitHubbier182/cities-skylines-city-air-mobility

The released source snapshot is tagged `v1.2.4`.
