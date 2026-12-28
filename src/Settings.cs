// Hand Control - settings.ini and the log file.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace HandControl
{
    internal static class Log
    {
        static string file;
        static readonly object gate = new object();
        public static string ErrorFile;

        // Hand Control stays on for weeks and writes about two lines a second (18 MB a day). So the log is
        // kept to two files of at most 10 MB each: when last-run.log is full it becomes last-run.old.log
        // (the one before that is thrown away) and a new one is started. About a day of history, 20 MB at most.
        const long MaxChars = 10L * 1024 * 1024;
        static long written;
        static string startedAt = "";

        public static void Start(string path)
        {
            file = path; written = 0;
            startedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            try { File.WriteAllText(path, "", Encoding.UTF8); } catch { file = null; }
        }

        public static bool On { get { return file != null; } }

        // Numbers and words only. The camera picture is never written anywhere.
        public static void Write(string s)
        {
            if (file == null) return;
            lock (gate)
            {
                try
                {
                    if (written > MaxChars) Roll();
                    string line = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + s + "\r\n";
                    File.AppendAllText(file, line, Encoding.UTF8);
                    written += line.Length;
                }
                catch { }
            }
        }

        static void Roll()
        {
            written = 0;
            string old = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + ".old.log");
            try { if (File.Exists(old)) File.Delete(old); File.Move(file, old); }
            catch { try { File.WriteAllText(file, "", Encoding.UTF8); } catch { } }      // could not keep the old one: start again all the same
            string note = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " LOG continued on " + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
                          "; this run started " + startedAt + "; earlier lines are in " + Path.GetFileName(old) + "\r\n";
            try { File.AppendAllText(file, note, Encoding.UTF8); written = note.Length; } catch { }
        }

        public static void Error(string where, Exception ex)
        {
            Write("ERROR " + where + ": " + ex);
            if (ErrorFile == null) return;
            lock (gate)
            {
                try { File.AppendAllText(ErrorFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + where + ": " + ex + "\r\n", Encoding.UTF8); } catch { }
            }
        }
    }

    internal sealed class Settings
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---- what the user may change (settings.ini)
        public int Fps = 15;                    // tracking speed while a hand is in view
        public int IdleFps = 5;                 // while no hand is in view
        public string Delegate = "GPU";         // GPU or CPU
        public string Camera = "";              // part of the camera's name; empty = Windows default
        public bool Mirror = true;
        public bool ShowPreviewAtStart = true;
        public bool Marker = true;
        public string MarkerCorner = "bottomleft"; // topleft, topright, bottomleft, bottomright

        public double ActiveLeft = 0.20, ActiveRight = 0.80, ActiveTop = 0.15, ActiveBottom = 0.60;
        public double Smoothing = 1.0;          // bigger = steadier but slower pointer
        public double PinchClose = 0.26, PinchOpen = 0.40;
        public double WakeHoldMs = 500;         // open palm this long wakes it
        public double SleepAfterSeconds = 4;    // no hand for this long = needs waking again
        public double TypingPauseMs = 1200;

        public bool Clicks = true, Scroll = true, MediaGestures = true, Island = true;
        public string ScrollDirection = "up";   // "up": hand up = page moves up. "natural": like a touch screen
        public double ScrollSpeed = 1.0;
        public double IslandZone = 0.40;        // open palm above this line (0 = top of picture) opens the notch
        public double SwipeDistance = 0.22;
        public double PushGrow = 1.28;
        public int NotchTabs = 8;               // pages in Our Notch (8 since its Ask Claude page was added)

        public bool Hotkey = true;              // Ctrl+Alt+H (pause) and Ctrl+Alt+J (head pointer on / off)

        // ---- head and eyes
        public bool HeadControl = true;         // watch the face as well as the hand
        public string HeadWake = "mouth";       // mouth = open the mouth wide for a moment to turn the head pointer on / off; off = only Ctrl+Alt+J
        public int HeadWakeMs = 600;
        public double MouthOpen = 0.55;         // how wide "wide" is, 0..1
        public double HeadSpeed = 1.0;
        public string HeadClick = "blink";      // blink, dwell or off
        public double BlinkClose = 0.55;        // eyes count as shut above this, 0..1
        public int BlinkClickMs = 400;          // shut at least this long = click (an ordinary blink is far shorter)
        public int DwellMs = 1200;
        public bool HeadPinchClick = true;      // a pinch clicks where the head points
        public bool LookZones = true;           // look up = notch, look down = dock
        public double LookAmount = 0.30;        // how much further up / down than normal the eyes must look, 0..1
        public int LookHoldMs = 900;
        public bool AutoCalibrate = true;       // eyes not set up yet: start the calibration by itself once a face is in view
        public bool EyePointer = true;          // once the eyes are calibrated: the pointer goes where they rest
        public double EyeJump = 0.16;           // ...when that is at least this far from the pointer (in screen widths)
        public int EyeDwellMs = 650;            // ...and they have rested there this long
        public bool EyeSnap = true;             // the eyes land on the nearest thing that can be pressed (button, link, tab), not on bare screen
        public double EyeSnapReach = 1.2;       // ...if it is within this many "typical misses" of the calibration
        public bool ClickSnap = true;           // a press just beside something pressable is given to it
        public double ClickSnapReach = 0.018;   // ...if it is this close (in screen widths)

        // ---- this run only (command line)
        public string RenderCalib;              // testing: draw the calibration screens into this picture file and exit
        public string LogFile;
        public bool Hidden, Dev, NoInput, StartPaused;
        public string TestImages;               // run the tracker on the sample photos and write the result here
        public string SelfTest;                 // write PASS / FAIL lines here and exit
        public string Sim;                      // play a made-up hand (real pointer!) : name of the scene
        public string SimLog;
        public int SimX = -1;                   // 'dock' scene: screen x of the icon to pinch (-1 = only hover, no click)
        public bool SimHover;                   // 'dock' scene: go to SimX but do not pinch

        public string Dir;
        string path;

        public static Settings Load(string dir, string[] args)
        {
            Settings s = new Settings();
            s.Dir = dir;
            s.path = Path.Combine(dir, "settings.ini");
            if (File.Exists(s.path))
            {
                bool hasHead = false, hasEye = false;
                foreach (string raw in File.ReadAllLines(s.path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';' || line[0] == '[') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    if (key.Equals("HeadControl", StringComparison.OrdinalIgnoreCase)) hasHead = true;
                    if (key.Equals("EyePointer", StringComparison.OrdinalIgnoreCase)) hasEye = true;
                    s.Apply(key, line.Substring(eq + 1).Trim());
                }
                if (!hasHead || !hasEye) s.Save();      // a file from an older version: add the new lines, keep the old values
            }
            else s.Save();

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                string next = i + 1 < args.Length ? args[i + 1] : null;
                if (a == "--log" && next != null) { s.LogFile = next; i++; }
                else if (a == "--hidden") s.Hidden = true;
                else if (a == "--dev") s.Dev = true;
                else if (a == "--no-input") s.NoInput = true;
                else if (a == "--set" && next != null)
                {
                    // testing: one setting for this run only, e.g. --set SleepAfterSeconds=30
                    int q = next.IndexOf('=');
                    if (q > 0) s.Apply(next.Substring(0, q).Trim(), next.Substring(q + 1).Trim());
                    i++;
                }
                else if (a == "--paused") s.StartPaused = true;
                else if (a == "--test-images" && next != null) { s.TestImages = next; i++; }
                else if (a == "--selftest" && next != null) { s.SelfTest = next; i++; }
                else if (a == "--render-calib" && next != null) { s.RenderCalib = next; i++; }
                else if (a == "--sim" && next != null) { s.Sim = next; i++; }
                else if (a == "--sim-log" && next != null) { s.SimLog = next; i++; }
                else if (a == "--sim-hover") s.SimHover = true;
                else if (a == "--sim-x" && next != null) { int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out s.SimX); i++; }
                else if (a == "--delegate" && next != null) { s.Delegate = next.ToUpperInvariant(); i++; }
                else if (a == "--fps" && next != null) { s.Fps = ParseInt(next, s.Fps); i++; }
            }
            return s;
        }

        static bool OnOff(string v, bool dflt)
        {
            v = v.ToLowerInvariant();
            if (v == "on" || v == "yes" || v == "true" || v == "1") return true;
            if (v == "off" || v == "no" || v == "false" || v == "0") return false;
            return dflt;
        }

        static double ParseD(string v, double dflt)
        {
            double d;
            return double.TryParse(v.Replace(',', '.'), NumberStyles.Float, Inv, out d) ? d : dflt;
        }

        static int ParseInt(string v, int dflt)
        {
            int d;
            return int.TryParse(v, NumberStyles.Integer, Inv, out d) ? d : dflt;
        }

        static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }

        void Apply(string key, string v)
        {
            switch (key.ToLowerInvariant())
            {
                case "fps": Fps = (int)Clamp(ParseInt(v, Fps), 5, 30); break;
                case "idlefps": IdleFps = (int)Clamp(ParseInt(v, IdleFps), 1, 15); break;
                case "delegate": Delegate = v.ToUpperInvariant() == "CPU" ? "CPU" : "GPU"; break;
                case "camera": Camera = v; break;
                case "mirror": Mirror = OnOff(v, Mirror); break;
                case "showpreviewatstart": ShowPreviewAtStart = OnOff(v, ShowPreviewAtStart); break;
                case "marker": Marker = OnOff(v, Marker); break;
                case "markercorner": MarkerCorner = v.ToLowerInvariant(); break;
                case "activeleft": ActiveLeft = Clamp(ParseD(v, ActiveLeft), 0, 0.45); break;
                case "activeright": ActiveRight = Clamp(ParseD(v, ActiveRight), 0.55, 1); break;
                case "activetop": ActiveTop = Clamp(ParseD(v, ActiveTop), 0, 0.45); break;
                case "activebottom": ActiveBottom = Clamp(ParseD(v, ActiveBottom), 0.5, 1); break;
                case "smoothing": Smoothing = Clamp(ParseD(v, Smoothing), 0.2, 5); break;
                case "pinchclose": PinchClose = Clamp(ParseD(v, PinchClose), 0.08, 0.6); break;
                case "pinchopen": PinchOpen = Clamp(ParseD(v, PinchOpen), 0.15, 0.9); break;
                case "wakeholdms": WakeHoldMs = Clamp(ParseD(v, WakeHoldMs), 150, 3000); break;
                case "sleepafterseconds": SleepAfterSeconds = Clamp(ParseD(v, SleepAfterSeconds), 1, 600); break;
                case "typingpausems": TypingPauseMs = Clamp(ParseD(v, TypingPauseMs), 0, 10000); break;
                case "clicks": Clicks = OnOff(v, Clicks); break;
                case "scroll": Scroll = OnOff(v, Scroll); break;
                case "mediagestures": MediaGestures = OnOff(v, MediaGestures); break;
                case "island": Island = OnOff(v, Island); break;
                case "scrolldirection": ScrollDirection = v.ToLowerInvariant() == "natural" ? "natural" : "up"; break;
                case "scrollspeed": ScrollSpeed = Clamp(ParseD(v, ScrollSpeed), 0.1, 10); break;
                case "islandzone": IslandZone = Clamp(ParseD(v, IslandZone), 0.1, 0.6); break;
                case "swipedistance": SwipeDistance = Clamp(ParseD(v, SwipeDistance), 0.08, 0.6); break;
                case "pushgrow": PushGrow = Clamp(ParseD(v, PushGrow), 1.08, 2.5); break;
                case "notchtabs": NotchTabs = (int)Clamp(ParseInt(v, NotchTabs), 1, 20); break;
                case "hotkey": Hotkey = OnOff(v, Hotkey); break;
                case "headcontrol": HeadControl = OnOff(v, HeadControl); break;
                case "headwake": HeadWake = v.Trim().ToLowerInvariant() == "off" ? "off" : "mouth"; break;
                case "headwakems": HeadWakeMs = (int)Clamp(ParseInt(v, HeadWakeMs), 200, 3000); break;
                case "mouthopen": MouthOpen = Clamp(ParseD(v, MouthOpen), 0.2, 0.95); break;
                case "headspeed": HeadSpeed = Clamp(ParseD(v, HeadSpeed), 0.2, 4); break;
                case "headclick": { string c = v.Trim().ToLowerInvariant(); HeadClick = c == "dwell" ? "dwell" : c == "off" ? "off" : "blink"; break; }
                case "blinkclose": BlinkClose = Clamp(ParseD(v, BlinkClose), 0.2, 0.95); break;
                case "blinkclickms": BlinkClickMs = (int)Clamp(ParseInt(v, BlinkClickMs), 250, 1000); break;
                case "dwellms": DwellMs = (int)Clamp(ParseInt(v, DwellMs), 400, 5000); break;
                case "headpinchclick": HeadPinchClick = OnOff(v, HeadPinchClick); break;
                case "lookzones": LookZones = OnOff(v, LookZones); break;
                case "lookamount": LookAmount = Clamp(ParseD(v, LookAmount), 0.05, 0.9); break;
                case "lookholdms": LookHoldMs = (int)Clamp(ParseInt(v, LookHoldMs), 300, 5000); break;
                case "eyepointer": EyePointer = OnOff(v, EyePointer); break;
                case "autocalibrate": AutoCalibrate = OnOff(v, AutoCalibrate); break;
                case "eyejump": EyeJump = Clamp(ParseD(v, EyeJump), 0.03, 0.6); break;
                case "eyedwellms": EyeDwellMs = (int)Clamp(ParseInt(v, EyeDwellMs), 150, 3000); break;
                case "eyesnap": EyeSnap = OnOff(v, EyeSnap); break;
                case "eyesnapreach": EyeSnapReach = Clamp(ParseD(v, EyeSnapReach), 0.5, 3); break;
                case "clicksnap": ClickSnap = OnOff(v, ClickSnap); break;
                case "clicksnapreach": ClickSnapReach = Clamp(ParseD(v, ClickSnapReach), 0.004, 0.06); break;
            }
            if (PinchOpen < PinchClose + 0.05) PinchOpen = PinchClose + 0.05;
        }

        static string F(double d) { return d.ToString("0.###", Inv); }
        static string B(bool b) { return b ? "on" : "off"; }

        public void Save()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Hand Control settings. Change a value, save, then quit Hand Control and start it again.");
            sb.AppendLine("# README.md in this folder explains each one.");
            sb.AppendLine();
            sb.AppendLine("Fps=" + Fps);
            sb.AppendLine("IdleFps=" + IdleFps);
            sb.AppendLine("Delegate=" + Delegate);
            sb.AppendLine("Camera=" + Camera);
            sb.AppendLine("Mirror=" + B(Mirror));
            sb.AppendLine("ShowPreviewAtStart=" + B(ShowPreviewAtStart));
            sb.AppendLine("Marker=" + B(Marker));
            sb.AppendLine("MarkerCorner=" + MarkerCorner);
            sb.AppendLine();
            sb.AppendLine("ActiveLeft=" + F(ActiveLeft));
            sb.AppendLine("ActiveRight=" + F(ActiveRight));
            sb.AppendLine("ActiveTop=" + F(ActiveTop));
            sb.AppendLine("ActiveBottom=" + F(ActiveBottom));
            sb.AppendLine("Smoothing=" + F(Smoothing));
            sb.AppendLine("PinchClose=" + F(PinchClose));
            sb.AppendLine("PinchOpen=" + F(PinchOpen));
            sb.AppendLine("WakeHoldMs=" + F(WakeHoldMs));
            sb.AppendLine("SleepAfterSeconds=" + F(SleepAfterSeconds));
            sb.AppendLine("TypingPauseMs=" + F(TypingPauseMs));
            sb.AppendLine();
            sb.AppendLine("Clicks=" + B(Clicks));
            sb.AppendLine("Scroll=" + B(Scroll));
            sb.AppendLine("ScrollDirection=" + ScrollDirection);
            sb.AppendLine("ScrollSpeed=" + F(ScrollSpeed));
            sb.AppendLine("MediaGestures=" + B(MediaGestures));
            sb.AppendLine("Island=" + B(Island));
            sb.AppendLine("IslandZone=" + F(IslandZone));
            sb.AppendLine("SwipeDistance=" + F(SwipeDistance));
            sb.AppendLine("PushGrow=" + F(PushGrow));
            sb.AppendLine("NotchTabs=" + NotchTabs);
            sb.AppendLine("Hotkey=" + B(Hotkey));
            sb.AppendLine();
            sb.AppendLine("# Head and eyes (README.md, \"Head and eyes\")");
            sb.AppendLine("HeadControl=" + B(HeadControl));
            sb.AppendLine("HeadWake=" + HeadWake);
            sb.AppendLine("HeadWakeMs=" + HeadWakeMs);
            sb.AppendLine("MouthOpen=" + F(MouthOpen));
            sb.AppendLine("HeadSpeed=" + F(HeadSpeed));
            sb.AppendLine("HeadClick=" + HeadClick);
            sb.AppendLine("BlinkClose=" + F(BlinkClose));
            sb.AppendLine("BlinkClickMs=" + BlinkClickMs);
            sb.AppendLine("DwellMs=" + DwellMs);
            sb.AppendLine("HeadPinchClick=" + B(HeadPinchClick));
            sb.AppendLine("LookZones=" + B(LookZones));
            sb.AppendLine("LookAmount=" + F(LookAmount));
            sb.AppendLine("LookHoldMs=" + LookHoldMs);
            sb.AppendLine();
            sb.AppendLine("# Eye pointer (needs the eye calibration: tray menu, or Ctrl+Alt+K)");
            sb.AppendLine("EyePointer=" + B(EyePointer));
            sb.AppendLine("AutoCalibrate=" + B(AutoCalibrate));
            sb.AppendLine("EyeJump=" + F(EyeJump));
            sb.AppendLine("EyeDwellMs=" + EyeDwellMs);
            sb.AppendLine();
            sb.AppendLine("# Aiming for what was meant, like a phone keyboard (README.md, \"Aiming\")");
            sb.AppendLine("EyeSnap=" + B(EyeSnap));
            sb.AppendLine("EyeSnapReach=" + F(EyeSnapReach));
            sb.AppendLine("ClickSnap=" + B(ClickSnap));
            sb.AppendLine("ClickSnapReach=" + F(ClickSnapReach));
            try { File.WriteAllText(path, sb.ToString(), Encoding.UTF8); } catch (Exception ex) { Log.Error("settings save", ex); }
        }
    }
}
