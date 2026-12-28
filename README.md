# Hand Control

Use this PC by moving your hand in front of the webcam: move the pointer, click, drag, scroll,
open the notch (Our Notch) and reach the dock (Our Dock). Made on 2026-12-25, next to `our-notch`,
`our-dock` and `our-taskbar`. It does not change any of those; it only moves the pointer and
presses keys, the same way a mouse and keyboard would.

**Privacy: the camera picture never leaves this PC and is never saved to disk. Nothing is sent to
any server.** The picture is looked at inside this app, turned into 21 points of the hand (and, with
head and eye control, fifteen numbers about the face: where the nose is, how wide the face is, how far
the eyes and mouth are open, and which way the eyes and the head are turned), and thrown away. The
eye calibration keeps a small file of numbers, `gaze.ini`; it holds no picture. The app refuses every internet address, so it could
not send anything even by mistake.

## Put it on your own PC

You need Windows 10 or 11, a webcam, and Microsoft Edge's WebView2 engine (already part of
Windows 11 and of any Windows 10 with Edge). Nothing is installed.

1. Download this folder (on GitHub: Code > Download ZIP) and unzip it anywhere.
2. Double-click `build.cmd`. It builds `HandControl.exe` with the C# compiler that is part of Windows.
3. Double-click `HandControl.exe` and allow the camera if Windows asks.

The pointer, click, drag, scroll, head and eye features work on any PC. The notch and dock gestures
were made for two companion apps ("Our Notch" and "Our Dock"); without them those gestures simply
do nothing, and the "lower your hand to the bottom" gesture reaches the ordinary taskbar.
Files from Google and Microsoft that are included here are listed in `THIRD-PARTY-NOTICES.md`.

## Start, pause, quit

- **Start:** double-click `HandControl.exe` in this folder. A small window shows what the camera
  sees, and a marker appears in a corner of the screen (bottom left since 26 December 2026).
- **Pause / resume:** `Ctrl + Alt + H`, or click the hand icon near the clock (the tray), or the
  Pause button in the camera window. While paused the camera is switched off (its light goes out).
- **Quit:** right-click the tray icon > Quit Hand Control.
- **The camera window:** close it with the X or "Hide Window"; hand control keeps running.
  Bring it back from the tray icon > Show Camera View.
- **The tray icon** is a white hand (an eye while your head and eyes steer, two bars while paused)
  with a small dot in the same colour as the marker.

It does not start by itself when you sign in. You start it when you want it.

## You are always in charge

- **Move the real mouse or trackpad:** the hand lets go at once, and the head pointer turns off. Show
  an open hand (or open your mouth wide, for the head pointer) to take over again.
- **Press Esc:** hand control pauses and the camera goes off. `Ctrl + Alt + H` turns it back on.
- **Typing:** while you type, hand control waits (about a second after the last key).
- **No hand in view for 4 seconds:** it goes to sleep and does nothing until it sees an open hand.

## The marker (bottom-left corner)

| Marker | Meaning |
|---|---|
| Orange dot, "Ready" | Watching, but it will not move anything until you show an open hand. |
| Green dot, "Pointing", "Scrolling", "Notch" ... | Your hand is steering, and what it thinks the hand is doing. |
| Blue dot, "Eye pointer", "Head pointer", "Eyes shut" ... | Your eyes and head are steering the pointer. |
| Grey dot, "Paused" | Paused, camera off. The marker then disappears. |
| Red dot, "Camera problem" | The camera could not be opened (see Problems below). |

One colour means one thing everywhere: on the marker, the tray icon and in the camera window.

## Gestures

Sit so your hand is in the middle of the picture, **palm facing the camera**, about 40 to 70 cm away.
The blue dashed box in the camera window is the area that stands for the whole screen.

| Do this | What happens |
|---|---|
| **Open hand**, held still for half a second | Wakes it up ("Awake"). |
| **Point** with one finger (the others curled, like saying "one") | The pointer follows your fingertip. |
| **Pinch** thumb and first finger together, then let go | Left click. Two quick pinches = double click. |
| **Pinch and hold**, move the hand, let go | Drag. |
| **Pinch thumb and middle finger** | Right click. |
| **Two fingers up** (first and middle), move the hand up or down | Scroll. |
| **Fist** | Rest. Nothing moves. Use it to lower your arm without the pointer wandering. |
| **Point and lower the hand to the bottom of the blue box** | The pointer settles on the dock's row of icons, so one is easy to pinch. Beside the dock (left or right) it settles on the bottom edge instead: the hidden Windows taskbar slides up and the pointer rests on it. |
| **Open hand raised above the orange line** (top part of the picture) | Opens the notch ("Island"). |
| ... while the notch is open: **swipe the open hand sideways** | Next page (swipe right) or previous page (swipe left). |
| ... while the notch is open: **point** | The pointer stays inside the notch, so you can pinch its buttons. |
| ... while the notch is open: **push the open palm towards the camera** | Play / pause the music (the notch's own middle-click). |
| ... while the notch is open: **fist** | Closes the notch. The pointer goes back to where it was. |
| Notch closed: **swipe the open hand right / left** | Next / previous track. |
| Notch closed: **push the open palm towards the camera** | Play / pause. |

If the track gestures fire by accident when you wave your hand about, set `MediaGestures=off` in
`settings.ini`.

## Head and eyes

This part uses Google's face model, `web\models\face_landmarker.task` (downloaded on 2026-12-25).
If that file is ever missing, head and eye control stays off and everything else works as before.

### The eye pointer (calibrate once: `Ctrl + Alt + K`)

Your **eyes** take the pointer to the place you look at, your **head** fine-tunes it, and a **long
blink** clicks. It needs a 45-second calibration first, so it can learn how your eyes look to this
camera when you look at each part of the screen:

1. Sit as you normally do. Press `Ctrl + Alt + K` (or tray icon > Calibrate Eyes). The first time, when your eyes are not
   set up yet, it starts by itself a few seconds after Hand Control sees your face (`AutoCalibrate=off` stops that).
2. The screen goes dark and a white dot glides to 13 places. Keep your eyes on it the whole time. If your eyes
   were elsewhere for too many dots it says "That didn't take" and changes nothing, so a bad result is never used.
3. "Close both eyes": keep them shut until you hear the sound. This sets the blink-click for your eyes.
4. "Open your mouth wide", then close it. This sets the on/off signal for your mouth.
5. It says how well it fitted ("Sharp", "Good", "Rough") and turns the eye pointer on. Esc cancels at any time, and then nothing is changed.

After that:

| Do this | What happens |
|---|---|
| **Look at a place and rest your eyes there** (about a third of a second) | The pointer jumps there. It only jumps when you look well away from where it is, so reading or glancing near it does not drag it about. |
| **Turn or nod your head a little** | Fine-tunes the pointer the last bit of the way. |
| **Long blink** | Click (see the table below). |

A webcam sees your eyes far less sharply than a real eye tracker, so the jump gets you close (the
result screen says how close) and the head does the rest. Calibrate again whenever you move the
camera, change how you sit, or it starts landing off; it only holds for the camera it was made with.
Turn it off with tray icon > Pointer Follows Your Eyes (or `EyePointer=off`); the head pointer then
works alone, as below.

### Aiming for what you meant

A phone keyboard does not take your finger at face value: it works out which key you most likely
meant. Hand Control does the same for the eyes and for blink and dwell clicks.

- **Where the eyes land.** When your eyes rest somewhere, Hand Control asks Windows what can be pressed
  around that place (buttons, links, tabs, tick boxes, menu items, list rows, desktop icons, typing
  boxes, and Our Dock). Each is scored by how close it is, measured in "typical misses" of your own
  calibration, and by how pressable it is; things you pressed earlier in this run count a little more.
  The pointer lands on the middle of the winner. With nothing near enough it lands on the look itself,
  as before. The head still fine-tunes afterwards, and the same look does not pull the pointer back.
- **Where a click lands.** If a blink or dwell click falls on empty space just beside something
  pressable (within about 70 pixels on this screen), the pointer hops onto it first, so the click is not
  wasted. A click that is already on a button, on text or in a typing box is never moved.

Good to know:

- It makes the pointer land *on something*; it cannot know which of two things you meant when they are
  closer together than your calibration is accurate. With a "Rough" fit the first landing is often a
  neighbour, and a small head movement finishes it. A sharper calibration makes it land right more often.
- It only knows what Windows can describe. Pictures, maps, videos, games and some apps that draw
  everything themselves (Our Notch among them) offer nothing to aim at, so there the pointer behaves as before.
- Asking takes Windows a fifth to a third of a second, on a thread of its own, so the pointer never
  waits on it for long: if no answer comes in time the pointer goes to the look itself.
- Only positions and kinds of things are used. Their names are never stored, shown or written to the log.
- The first time it asks a browser, the browser may switch on its accessibility support, which can make
  very heavy pages a little slower.
- Switch either part off with `EyeSnap=off` or `ClickSnap=off`.

### Head, blinks and looks

| Do this | What happens |
|---|---|
| **Open your mouth wide** for about half a second (or press `Ctrl + Alt + J`) | Turns the head and eye pointer on. The marker goes blue. Do it again to turn it off. |
| **Turn or nod your head a little** | The pointer moves that way, like a mouse: small slow movements for aiming, quicker ones to cross the screen. There is no fixed middle, so you can turn back and sit comfortably. |
| **Close both eyes for about half a second**, head still, then open | Left click where the pointer is. The pointer holds still while your eyes are shut. |
| **Close both eyes for about one and a half seconds** | Right click. |
| **Look up** at the top of the screen and hold for a second | Opens the notch. |
| **Look down** at the bottom of the screen and hold for a second | The pointer jumps to the dock. |
| **Pinch** thumb and first finger (hand in view, but not woken with an open hand) | Clicks where the head points. Pinch and hold, move your head, let go = drag. |

How head and hand share: **the hand comes first.** While the hand is awake and in view, the head
waits; when the hand rests or leaves, the head carries on from where the pointer is.

Things that never click: an ordinary blink, a wink (both eyes must close), half-closed eyes, eyes
shut for more than two and a half seconds, and eyes hidden while your head moves (looking down at
the keyboard, turning away).

The head pointer turns itself off when you move the real mouse, when no face is in view for 4
seconds, and when you pause. Typing makes it wait, like the hand.

If you would rather click by resting the pointer, set `HeadClick=dwell`. To stop the mouth from
turning it on (if talking or yawning does it), set `HeadWake=off` and use `Ctrl + Alt + J`.

## What it uses

On this laptop (measured on 2026-12-25, FaceTime camera, 640 x 480):

- About **2% of the processor** while tracking a hand (15 pictures a second; finding the hand takes
  about 11 thousandths of a second per picture on the graphics chip).
- About **1% while waiting** for a hand (it drops to 5 pictures a second). Add about 1% while the
  camera window is showing.
- About 550 MB of memory, most of it the built-in Edge engine that runs the hand tracker.
- With the graphics chip switched off (`Delegate=CPU`) it costs several times more. Leave it on GPU.

With head and eye control on (measured on 2026-12-25 with nobody in front of the camera, so treat it
as a rough figure): about **2% of the processor**, both while waiting (hand and face looked for 5
times a second) and with the head pointer on (both 15 times a second; finding the face takes about 6
thousandths of a second per picture). Memory about 610 MB. `HeadControl=off` stops it looking for a
face at all and brings back the figures above.

The camera and the graphics chip also draw some power that these figures do not show. On battery,
pause it (`Ctrl + Alt + H`) when you are not using it.

## What was downloaded

Everything is inside this folder. Nothing was installed and no setting of Windows was changed.

| File | Size | From | What it is |
|---|---|---|---|
| `web\mediapipe\wasm\vision_wasm_internal.wasm` | 13.8 MB | jsDelivr, npm package `@mediapipe/tasks-vision` 1.5.0 | Google's MediaPipe hand-tracking engine |
| `web\mediapipe\wasm\vision_wasm_internal.js` | 0.35 MB | same package | its loader |
| `web\mediapipe\vision_bundle.mjs` (+ `LICENSE`) | 0.17 MB | same package | its interface |
| `web\models\hand_landmarker.task` | 7.8 MB | storage.googleapis.com/mediapipe-models | Google's hand model |
| `web\models\face_landmarker.task` | 3.6 MB | storage.googleapis.com/mediapipe-models | Google's face model, for head and eye control |
| `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.WinForms.dll`, `WebView2Loader.dll` (+ licence) | 0.9 MB | nuget.org, `Microsoft.Web.WebView2` 1.0.4443.33 | Microsoft's kit for showing a web page inside an app (signed by Microsoft) |
| `web\test\*.jpg` (3 photos) | 0.13 MB | storage.googleapis.com/mediapipe-tasks | Google's sample hand photos, for testing without the camera |

The four MediaPipe files were checked against the check-sums jsDelivr publishes. The rest of the
9.9 MB Microsoft package was deleted after the three files were taken out of it.

The app itself (`HandControl.exe`, 0.1 MB) is built from `src\` with the compiler that ships with
Windows. `browser-data\` (about 60 MB) is the scratch space of the built-in Edge engine; it holds
no pictures and can be deleted whenever Hand Control is not running.

## Settings

`settings.ini` in this folder (tray icon > Open settings file). Change a value, save, quit Hand
Control and start it again.

| Setting | Meaning |
|---|---|
| `Fps`, `IdleFps` | Pictures a second while a hand is about (15) and while waiting (5). |
| `Delegate` | `GPU` (graphics chip, light) or `CPU`. |
| `Camera` | Part of a camera's name, for example `Brio`. Empty = automatic: an external webcam if one is plugged in, otherwise the laptop's own. It switches by itself when a webcam is plugged in or pulled out. Also in the tray menu. |
| `Mirror` | `on` = the picture is like a mirror (move right, pointer goes right). |
| `ShowPreviewAtStart` | Show the camera window when starting. |
| `Marker`, `MarkerCorner` | The corner marker: `on`/`off`, and `topleft`, `topright`, `bottomleft` or `bottomright` (now `bottomleft`). In a bottom corner it sits level with Our Dock; if the Windows taskbar is on screen it sits just above that instead. |
| `ActiveLeft/Right/Top/Bottom` | The blue box, as parts of the picture (0 to 1). A smaller box = less arm movement, less precise. |
| `Smoothing` | 1 = normal. Higher = steadier but slower pointer. |
| `PinchClose`, `PinchOpen` | How close thumb and finger must come to click (0.26) and how far apart to let go (0.40). If clicks do not register, raise `PinchClose` a little (0.30); if it clicks by itself, lower it (0.22). The camera window shows the live numbers. |
| `WakeHoldMs`, `SleepAfterSeconds`, `TypingPauseMs` | Waking, sleeping and typing waits. |
| `Clicks`, `Scroll`, `MediaGestures`, `Island` | Switch each group of gestures `on` or `off`. |
| `ScrollDirection`, `ScrollSpeed` | `up` = hand up scrolls up; `natural` = the other way. |
| `IslandZone` | The orange line: an open hand above it opens the notch (0.4 = top 40% of the picture). |
| `SwipeDistance`, `PushGrow` | How big a swipe and a push must be. |
| `NotchTabs` | How many pages Our Notch has (8). Change it if the notch gains or loses a page. |
| `Hotkey` | `off` frees Ctrl + Alt + H, Ctrl + Alt + J and Ctrl + Alt + K. |
| `EyePointer`, `EyeJump`, `EyeDwellMs` | `EyePointer=off` stops the eyes moving the pointer. `EyeJump` (0.16) is how far from the pointer you must look before it jumps, as a share of the screen's width; raise it if it jumps too readily. `EyeDwellMs` (650) is how long the eyes must rest first. After a jump the eyes leave the pointer alone for about a second, and they never move it while your head is moving it. |
| `EyeSnap`, `EyeSnapReach` | `EyeSnap=on` lands the eyes on the nearest thing that can be pressed. `EyeSnapReach` (1.2) is how far away it may be, in typical misses of your calibration; lower it (0.8) if the pointer is pulled onto things you were not looking at. |
| `ClickSnap`, `ClickSnapReach` | `ClickSnap=on` gives a blink or dwell click that falls just beside a button to that button. `ClickSnapReach` (0.018) is how close, as a share of the screen's width. Set `ClickSnap=off` if you often click empty space next to buttons on purpose. |
| `HeadControl` | `off` = never look for a face. Also in the tray menu ("Head and eye control"). |
| `HeadWake`, `HeadWakeMs`, `MouthOpen` | `mouth` = a wide-open mouth held for `HeadWakeMs` (600) turns the head pointer on and off; `off` = only Ctrl + Alt + J. `MouthOpen` (0.55) is how wide; raise it if talking sets it off. |
| `HeadSpeed` | 1 = normal. Higher = the pointer travels further for the same head movement. |
| `HeadClick`, `BlinkClose`, `BlinkClickMs`, `DwellMs` | `blink`, `dwell` (rest the pointer for `DwellMs`) or `off`. `BlinkClose` (0.55) is how shut the eyes must be; `BlinkClickMs` (400) is how long. |
| `HeadPinchClick` | `on` = a pinch clicks where the head points. |
| `LookZones`, `LookAmount`, `LookHoldMs` | Look up = notch, look down = dock (only while the eye pointer is off or not calibrated: with it on, the pointer already goes where you look). `LookAmount` (0.30) is how much further than normal the eyes must look; raise it if it fires by accident. |

## What was tested, and what still needs your hand

Tested on this PC on 2026-12-25:

- The hand tracker reads Google's three sample photos correctly (pointing, open hand, fist).
- The camera opens, 15 pictures a second, and keeps that speed with the camera window hidden.
- With a **made-up hand** driving the **real pointer**: pointer follows and stays steady, click,
  double click, drag, scroll, right click (8 of 8 checks); pointer lands on the dock, a pinch on a
  dock icon opens that window and a second pinch tucks it away, the hidden taskbar slides up beside
  the dock (5 of 5); the notch opens, goes one page forward and back, keeps the pointer inside,
  closes on a fist and the pointer returns (7 of 7).
- A pointer movement from outside stops the hand at once. Pause and resume by Ctrl + Alt + H and
  by command, camera off while paused, a second copy exits by itself, quit.
- 40 checks of the gesture rules on a pretend PC (sleep, wake, typing, swipes, push, and so on).
- Head and eyes: the face tracker finds the face in Google's three sample photos and gives sensible
  numbers (eyes open, mouth nearly closed, nose in the right place). On the camera it loads and runs
  15 times a second next to the hand tracker.
- Head and eyes, with a **made-up face**: 33 checks of the rules on a pretend PC (on and off by
  mouth, steering, fine aiming, screen edge, blinks that click and blinks that must not, look up and
  down, hand comes first, pinch click and drag, typing, real mouse, no face), and one practice run
  where the made-up face steered the real pointer onto a box and clicked it with a long blink (5 of 5).
- Without the face model the app starts as before: hand tracking runs, the log says "FACE MODEL missing".
- The Brio 100 webcam: with no camera chosen the app picks it over the built-in one, and reads a
  real face through it (eye and head direction numbers arrive 15 times a second).
- Eye pointer, with **made-up eyes**: 26 checks on a pretend PC. The calibration runs to the end in
  38 seconds and learns the made-up person to within about 1% of the screen; the pointer jumps to a
  steady look, ignores a glance and a look close to the pointer, lets the head fine-tune, and a long
  blink clicks without a jump; nobody at the camera, skipped steps and Esc are handled. Together with
  the hand and head checks that is 99 of 99.
- The face tracker gives eye-direction numbers for Google's three sample photos.
- Aiming for what you meant, on a pretend PC: 17 checks. Of two keys side by side the nearer one wins
  and the pointer goes to its middle; nothing near enough changes nothing; a key pressed often wins a
  near-tie; resting the eyes near a button lands on the button; the head can step off it without being
  pulled back; a slow or missing answer from Windows only costs a short wait; a blink-click 30 pixels
  beside a button presses the button, and one on text, on a button already, or too far away is left alone.
- Aiming, against real Windows (nothing clicked, pointer not moved): with an invisible test window
  holding two buttons side by side, a place just under the left one picked the left one and a place just
  under the right one picked the right one, and a place on text was left alone. On the real desktop it
  found the desktop icons around a place in about a fifth of a second.

Not tested, because they need a real hand or would have disturbed you:

- **How well the eye pointer serves in real use.** It was calibrated on real eyes on 2026-12-25 (Brio 100):
  the fit landed within about 6% of the screen across and 11% up and down ("Rough"), and in the next
  half minute the pointer jumped 9 times to where the eyes rested. Whether those jumps felt right, and
  whether the long blink clicked, has not been confirmed. A first attempt, with the eyes not on the
  dot, fitted no better than guessing; such a result is now refused.
- **Aiming for what you meant, with your real eyes.** Whether landing on buttons feels right, and how
  it behaves in the apps you use most (browser, Teams, Claude), has not been tried by anyone yet.
- **Blink click, mouth on/off and look up/down with your real face.** The calibration now measures
  the blink and mouth levels on you; the "looking up" level is still a sensible guess.
- **Changing camera while it runs** (plugging the webcam in or out).
- A **real hand** in front of the camera (the made-up hand is tidier than a real one, so the pinch
  and finger thresholds may need a small adjustment).
- **Esc** from the real keyboard, and the tray icon's menu.
- The track gestures on real music (they would have skipped your song).
- The plain Windows taskbar with Our Dock switched off.
- Changing pages on the notch now that it has 8 pages.

### Two-minute checklist

1. Double-click `HandControl.exe`. The camera window appears and the marker says "Ready".
2. Hold up an open hand, palm to the camera. The marker turns green, and the window draws
   lines over your hand.
3. Point with one finger and move it around the blue box. The pointer follows. Hold still: it stays still.
4. Point at an empty bit of the desktop and pinch thumb to first finger. The window says "(pinched)".
   Pinch, hold and move to drag a window by its title bar.
5. Two fingers up, move the hand up and down over a long page. It scrolls.
6. Point and lower the hand to the bottom of the blue box. The pointer sits on the dock; an icon
   grows under it. Pinch to open that app.
7. Raise an open hand above the orange line. The notch opens. Swipe sideways to change page. Make a fist to close it.
8. Move the mouse: the marker goes orange and the hand stops. Open hand again to carry on.
9. Press Esc: the marker says paused and the camera light goes out. `Ctrl + Alt + H` to turn it on again.
10. Right-click the tray icon > Quit Hand Control.

Head and eyes, two more minutes:

0. Press `Ctrl + Alt + K` and follow the dot (45 seconds). It ends with "Eyes calibrated" and the marker goes blue ("Eye pointer").
   Look at a far corner of the screen and rest your eyes there: the pointer jumps there.
1. If the marker is not blue, open your mouth wide for a moment with no hand raised.
2. Turn your head a little left and right, nod up and down. The pointer follows.
3. Aim at an empty bit of desktop, keep your head still, close both eyes for about half a second. It clicks.
4. Look up at the top of the screen for a second: the notch opens. Look down for a second: the pointer goes to the dock.
5. Open your mouth wide again, or move the mouse: the head pointer turns off.

If a step does not work, the two numbers at the bottom of the camera window ("thumb to first
finger") help: they should drop below 0.26 when you pinch and rise above 0.40 when you let go.

## Problems

- **"Camera problem"**: since 26 December 2026 Hand Control keeps trying by itself (every 3 seconds, then every 10) and carries on as soon as the camera is free, so no restart is needed. The cause is usually that another app is using the camera (a video call, the Camera app), or Windows
  is blocking it: Settings > Privacy > Camera > "Allow desktop apps to access your camera" must be on.
- **Wrong camera**: tray icon > Camera, pick the other one.
- **Pointer jitters**: more light on your hand, or set `Smoothing=1.5`.
- **It cannot tell a point from a fist**: face the palm to the camera and keep the other fingers well curled.
- **The notch pages go to the wrong page**: the notch has a different number of pages than `NotchTabs`.
- **The head pointer does nothing / "Head control needs the face model"**: `web\models\face_landmarker.task` is missing.
- **The eye pointer lands off, or jumps when you did not mean it**: calibrate again (`Ctrl + Alt + K`), sitting as you
  normally do, with light on your face and not behind you. Still jumpy: raise `EyeJump` (0.25) or `EyeDwellMs` (900).
- **"Calibration didn't finish"**: your face was out of view or your eyes were hidden (glasses glare, looking down) for too many dots.
- **Blinks do not click**: calibrate again and keep both eyes shut until the sound, or lower `BlinkClose` by hand. **It clicks when you blink normally**: raise `BlinkClickMs` (550).
- **The head pointer turns on while you talk**: raise `MouthOpen` (0.7) or set `HeadWake=off`.
- `last-run.log` in this folder (kept to 10 MB; the part before that is in `last-run.old.log`, about a day in all) is a record of the latest run: which camera, what the calibration measured, when the
  pointer was taken over. Words and numbers only, never pictures; it is replaced at each start.
- `error.log` appears in this folder if something inside the app goes wrong. `HandControl.exe --log C:\some\file.txt`
  writes what it does (numbers and words only, never pictures).

## Remove it

Quit it, then delete this folder. Nothing else was changed on the PC.

## For whoever changes it next

- Build: quit Hand Control, then run `build.cmd` (built-in `csc.exe`, so the source stays C# 5).
- `src\Head.cs` holds the head and eye rules (it gets fifteen numbers per picture from `web\app.js`: the
  `g|...` message). The hand engine is not touched by it; `MainForm.cs` decides who steers.
- `src\Gaze.cs` is the eye pointer: the learned map from eye and head numbers to a place on the screen
  (a small ridge regression, saved in `gaze.ini`), the "eyes are resting here" detector, and the
  calibration script. `src\Calib.cs` draws the calibration screen. `src\Look.cs` holds the colours, the
  icons, the status pill and the dark tray menu; `build.cmd` puts `src\app.ico` into the program.
- `src\Targets.cs` is the aiming: `Aim.Pick` scores the pressable things near a place, and `TargetFinder`
  asks Windows for them (UI Automation, on its own thread, at most about a third of a second a look-round).
  `Head.cs` uses it where the eyes jump and in `AimClick`, through `IWorld.TargetsNear`.
  `--targets-at X,Y <file>` writes what it finds around a screen place (counts, kinds and sizes, no names).
- `--calibrate` starts the eye calibration in the running copy. `--render-calib <file.png>` draws the
  calibration screens, the icons and the pill into picture files (no camera) and rewrites `src\app.ico`.
- `src\Engine.cs` holds the gesture rules; `src\Actions.cs` moves the pointer and looks at Our Notch,
  Our Dock and the taskbar from outside (window titles "Our Notch", "Our Dock", "Our Dock backdrop",
  and the notch's `LastTab` line in its `settings.ini`, read only); `web\app.js` runs the camera and the tracker.
- Other commands: `--quit`, `--toggle`, `--show`, `--head` (head pointer on / off), `--hidden`, `--paused`,
  `--no-input` (watch but never move anything), `--set Name=Value` (one setting for this run only).
- Checks: `--selftest <file>` (pretend PC), `--test-images <file>` (sample photos), and practice runs
  that move the **real pointer** for a few seconds: `--sim pad|dock|notch|takeover|taskbar|head --sim-log <file>`
  (`dock` clicks only with `--sim-x <screen x of the icon>`; add `--sim-hover` to go there without clicking).
- Changing the notch page is done by clicking its page icons (44 apart, from the notch's layout). If Our
  Notch's layout changes, `NotchWinW`, `OpenW`, `TabPitch` and `TabRowMid` in `src\Actions.cs` must follow.

## Licence

MIT: see `LICENSE`. The MediaPipe files and models and the Microsoft WebView2 files keep their own
licences: see `THIRD-PARTY-NOTICES.md`.
