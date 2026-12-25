// Hand Control - the window that shows what the camera sees, the tray icon, the on/off shortcut,
// and the glue between the tracking page and the gesture engine.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HandControl
{
    internal sealed class MainForm : Form
    {
        const string Origin = "https://handcontrol.example";
        const int HotkeyId = 0x4843, HotkeyHeadId = 0x4844, HotkeyCalibId = 0x4845;
        HeadEngine head;
        bool hotkeyHeadOn, hotkeyCalibOn;
        // eye calibration
        GazeModel gazeModel;                         // what the last calibration learned (gaze.ini), or null
        GazeCalibration calib; CalibForm calibForm; double calibCloseAt = -1; int calibNotes;
        bool calibOffered; double faceSteadySince = -1, lastRealInput = -1e9;      // the calibration starts by itself once, when the eyes are not set up yet
        string gazePath;
        ToolStripMenuItem miEye, miCalib;
        EventWaitHandle evCalib;
        int sentFace = -1;
        string faceModel = "";                       // "", ok, missing or error
        bool HeadUsable { get { return cfg.HeadControl && faceModel != "missing" && faceModel != "error"; } }
        double lastFaceAt = -1e9, lastFaceLog;
        long faceFrames, faceSeen;
        ToolStripMenuItem miHead, miHeadToggle;
        public Func<double, FaceFrame> FaceSim;      // testing: a made-up face
        public HeadEngine Head { get { return head; } }
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        readonly Settings cfg;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly RealActions act;
        readonly RealWorld world;
        readonly Engine engine;
        readonly Hooks hooks;
        readonly Marker marker;
        readonly NotifyIcon tray;
        readonly System.Windows.Forms.Timer timer;
        readonly string webDir, dataDir;
        readonly EventWaitHandle evQuit, evToggle, evShow, evHead;

        WebView2 web;
        CoreWebView2Environment env;
        bool pageReady, paused, quitting, previewShown, hotkeyOn;
        string camState = "starting", camDetail = "", camLabel = "";
        double pageFps, inferMs; int camW, camH; string pageDelegate = ""; bool pageHidden;
        int sentRate = -1;
        double lastTick, lastHud, lastSlow, lastFrameAt = -1e9, pausedNoteUntil;
        string note = ""; double noteUntil;
        string trayState = "";
        Point shownAt; bool haveShownAt;
        ToolStripMenuItem miToggle, miCamera;
        readonly List<string> cams = new List<string>();
        long frames, handFrames;

        // testing
        SimScript sim; TestPad pad; StreamWriter testOut; int testLeft;
        public Func<MainForm, SimScript> SimFactory;

        public MainForm(Settings cfg)
        {
            this.cfg = cfg;
            webDir = Path.Combine(cfg.Dir, "web");
            dataDir = Path.Combine(cfg.Dir, "browser-data");

            Text = "Hand Control";
            try { Icon = Look.AppIcon(); } catch { }
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(17, 17, 17);
            double s = 1;
            try { s = Math.Max(1.0, Native.GetDpiForSystem() / 96.0); } catch { }      // the screen's scaling (225% here)
            ClientSize = new Size((int)(480 * s), (int)(574 * s));
            MinimumSize = new Size((int)(320 * s), (int)(300 * s));
            Location = new Point(-32000, -32000);

            act = new RealActions(clock);
            act.DryRun = cfg.NoInput;
            act.OnNote = delegate(string t) { note = t; noteUntil = Now + 1300; };
            world = new RealWorld(cfg, act, clock);
            engine = new Engine(cfg, act, world);
            head = new HeadEngine(cfg, act, world);
            gazePath = Path.Combine(cfg.Dir, "gaze.ini");
            gazeModel = GazeModel.Load(gazePath);
            ApplyGazeModel();
            evCalib = new EventWaitHandle(false, EventResetMode.AutoReset, "HandControl.Calibrate");
            hooks = new Hooks(clock);
            hooks.OnRealMouse = OnRealMouse;
            hooks.OnRealKey = OnRealKey;
            marker = new Marker(cfg.MarkerCorner);

            tray = new NotifyIcon();
            tray.Text = "Hand Control";
            tray.ContextMenuStrip = BuildMenu();
            tray.MouseClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) TogglePause("tray icon"); };
            tray.Visible = true;

            evQuit = new EventWaitHandle(false, EventResetMode.AutoReset, "HandControl.Quit");
            evToggle = new EventWaitHandle(false, EventResetMode.AutoReset, "HandControl.Toggle");
            evShow = new EventWaitHandle(false, EventResetMode.AutoReset, "HandControl.Show");
            evHead = new EventWaitHandle(false, EventResetMode.AutoReset, "HandControl.Head");

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 15;
            timer.Tick += delegate { Tick(); };

            paused = cfg.StartPaused;
        }

        double Now { get { return clock.Elapsed.TotalMilliseconds; } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!hooks.Start()) Log.Write("WARNING real mouse / keyboard watchers did not start");
            if (cfg.Hotkey)
            {
                hotkeyOn = Native.RegisterHotKey(Handle, HotkeyId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x48);
                Log.Write("HOTKEY Ctrl+Alt+H " + (hotkeyOn ? "registered" : "NOT available (another program has it)"));
                hotkeyHeadOn = Native.RegisterHotKey(Handle, HotkeyHeadId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x4A);
                Log.Write("HOTKEY Ctrl+Alt+J " + (hotkeyHeadOn ? "registered" : "NOT available (another program has it)"));
                hotkeyCalibOn = Native.RegisterHotKey(Handle, HotkeyCalibId, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x4B);
                Log.Write("HOTKEY Ctrl+Alt+K " + (hotkeyCalibOn ? "registered" : "NOT available (another program has it)"));
            }
            lastTick = Now;
            timer.Start();
            UpdateTray();
            if (cfg.ShowPreviewAtStart && !cfg.Hidden) ShowPreview(); else HidePreview();
            InitWeb();
        }

        // ------------------------------------------------------------------ the tracking page

        async void InitWeb()
        {
            try
            {
                web = new WebView2();
                web.Dock = DockStyle.Fill;
                web.DefaultBackgroundColor = Color.FromArgb(17, 17, 17);
                Controls.Add(web);

                // Keep tracking at full speed while the preview window is out of sight.
                CoreWebView2EnvironmentOptions opt = new CoreWebView2EnvironmentOptions();
                opt.AdditionalBrowserArguments =
                    "--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows " +
                    "--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling --autoplay-policy=no-user-gesture-required";
                env = await CoreWebView2Environment.CreateAsync(null, dataDir, opt);
                await web.EnsureCoreWebView2Async(env);
                CoreWebView2 core = web.CoreWebView2;
                Log.Write("WEBVIEW runtime " + env.BrowserVersionString);

                core.Settings.AreDevToolsEnabled = cfg.Dev;
                core.Settings.AreDefaultContextMenusEnabled = cfg.Dev;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = cfg.Dev;

                // The page is served from this folder only. Every other address is refused,
                // so nothing the camera sees can be sent anywhere.
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += OnResource;
                core.PermissionRequested += OnPermission;
                core.WebMessageReceived += OnMessage;
                core.NewWindowRequested += delegate(object o, CoreWebView2NewWindowRequestedEventArgs a) { a.Handled = true; };
                core.ProcessFailed += delegate(object o, CoreWebView2ProcessFailedEventArgs a)
                {
                    Log.Write("WEBVIEW process failed: " + a.ProcessFailedKind);
                    camState = "error"; camDetail = "The tracking page stopped. Quit Hand Control and start it again.";
                };
                core.Navigate(Origin + "/index.html");
            }
            catch (Exception ex)
            {
                Log.Error("webview", ex);
                camState = "error"; camDetail = "Could not start the tracking page: " + ex.Message;
                MessageBox.Show("Hand Control could not start its camera page.\n\n" + ex.Message, "Hand Control", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        static string Mime(string ext)
        {
            switch (ext.ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": case ".mjs": return "text/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".wasm": return "application/wasm";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".png": return "image/png";
                case ".json": return "application/json";
                default: return "application/octet-stream";
            }
        }

        void OnResource(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                Uri u = new Uri(e.Request.Uri);
                if (u.Scheme == "https" && u.Host == "handcontrol.example")
                {
                    string rel = Uri.UnescapeDataString(u.AbsolutePath).TrimStart('/').Replace('/', '\\');
                    if (rel.Length == 0) rel = "index.html";
                    string full = Path.GetFullPath(Path.Combine(webDir, rel));
                    if (full.StartsWith(webDir + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(full))
                    {
                        FileStream fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
                        e.Response = env.CreateWebResourceResponse(fs, 200, "OK", "Content-Type: " + Mime(Path.GetExtension(full)) + "\r\nCache-Control: no-store");
                        return;
                    }
                    e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "");
                    Log.Write("WEB 404 " + u.AbsolutePath);
                    return;
                }
                if (u.Scheme == "blob" || u.Scheme == "data" || u.Scheme == "about") return;
                e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "");
                Log.Write("WEB blocked " + u.Scheme + "://" + u.Host);
            }
            catch (Exception ex) { Log.Error("resource", ex); }
        }

        void OnPermission(object sender, CoreWebView2PermissionRequestedEventArgs e)
        {
            bool ours = e.Uri != null && e.Uri.StartsWith(Origin, StringComparison.OrdinalIgnoreCase);
            e.State = (ours && e.PermissionKind == CoreWebView2PermissionKind.Camera) ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            Log.Write("PERMISSION " + e.PermissionKind + " -> " + e.State);
        }

        void Post(string s)
        {
            try { if (web != null && web.CoreWebView2 != null && pageReady) web.CoreWebView2.PostWebMessageAsString(s); }
            catch (Exception ex) { Log.Error("post", ex); }
        }

        static string D(double v) { return v.ToString("0.####", Inv); }

        void SendConfig()
        {
            Post("cfg|" + cfg.Fps + "|" + cfg.IdleFps + "|" + cfg.Delegate + "|" + cfg.Camera.Replace('|', ' ') + "|" + (cfg.Mirror ? 1 : 0) + "|" +
                 D(cfg.ActiveLeft) + "|" + D(cfg.ActiveRight) + "|" + D(cfg.ActiveTop) + "|" + D(cfg.ActiveBottom) + "|" + D(cfg.IslandZone));
        }

        void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string m;
            try { m = e.TryGetWebMessageAsString(); } catch { return; }
            if (string.IsNullOrEmpty(m)) return;
            try { HandleMessage(m); } catch (Exception ex) { Log.Error("message", ex); }
        }

        void HandleMessage(string m)
        {
            if (m[0] == 'f' && m.Length > 1 && m[1] == '|') { OnFrame(m); return; }
            if (m[0] == 'g' && m.Length > 1 && m[1] == '|') { OnFace(m); return; }
            string[] p = m.Split('|');
            switch (p[0])
            {
                case "ready":
                    pageReady = true;
                    Log.Write("PAGE ready");
                    SendConfig();
                    sentFace = -1;
                    Post("preview|" + (previewShown ? 1 : 0));
                    if (cfg.TestImages != null) StartImageTest();
                    else if (!paused && sim == null && cfg.Sim == null) Post("run|1");
                    break;
                case "cam":
                    camState = p[1];
                    if (p[1] == "ok") { camLabel = p.Length > 2 ? p[2] : ""; camDetail = ""; Log.Write("CAMERA on: " + camLabel + " " + (p.Length > 4 ? p[3] + "x" + p[4] : "")); ApplyGazeModel(); }
                    else if (p[1] == "error") { camDetail = p.Length > 2 ? p[2] : ""; Log.Write("CAMERA error: " + camDetail); }
                    else Log.Write("CAMERA " + p[1]);
                    break;
                case "model":
                    Log.Write("MODEL " + m.Substring(6));
                    break;
                case "fm":
                    // the face model: "fm|loaded on GPU in 300 ms", "fm|missing", "fm|error|why"
                    faceModel = p.Length > 1 && p[1] == "missing" ? "missing" : p.Length > 1 && p[1] == "error" ? "error" : "ok";
                    Log.Write("FACE MODEL " + m.Substring(3));
                    if (faceModel != "ok") head.Reset(Now);
                    break;
                case "s":
                    pageFps = Num(p, 1); inferMs = Num(p, 2); camW = (int)Num(p, 3); camH = (int)Num(p, 4);
                    pageDelegate = p.Length > 5 ? p[5] : ""; pageHidden = p.Length > 6 && p[6] == "1";
                    Log.Write("STAT fps=" + D(pageFps) + " infer=" + D(inferMs) + "ms cam=" + camW + "x" + camH + " " + pageDelegate +
                              " pageHidden=" + pageHidden + " hand=" + handFrames + "/" + frames + " armed=" + engine.Armed + " pose=" + engine.Pose +
                              " faceFps=" + D(Num(p, 7)) + " faceInfer=" + D(Num(p, 8)) + "ms");
                    frames = 0; handFrames = 0;
                    break;
                case "cams":
                    cams.Clear();
                    for (int i = 1; i < p.Length; i++) if (p[i].Length > 0) cams.Add(p[i]);
                    RebuildCameraMenu();
                    break;
                case "e":
                    Log.Write("PAGE error: " + (p.Length > 1 ? m.Substring(2) : ""));
                    break;
                case "ui":
                    if (p.Length > 1 && p[1] == "toggle") TogglePause("preview button");
                    else if (p.Length > 1 && p[1] == "hide") HidePreview();
                    break;
                case "imgf":
                    OnImageFace(p);
                    break;
                case "img":
                    OnImageResult(p);
                    break;
            }
        }

        static double Num(string[] p, int i)
        {
            double d;
            return i < p.Length && double.TryParse(p[i], NumberStyles.Float, Inv, out d) ? d : 0;
        }

        // "f|0|aspect"  or  "f|1|aspect|score|x,y,z,... (63)|wx,wy,wz,... (63)"
        HandFrame Parse(string[] p, int at)
        {
            HandFrame f = new HandFrame();
            f.T = Now;
            f.Present = p[at] == "1";
            double a = Num(p, at + 1);
            if (a > 0.2) f.Aspect = a;
            if (!f.Present) return f;
            f.Score = Num(p, at + 2);
            string[] v = p[at + 3].Split(',');
            if (v.Length < 63) { f.Present = false; return f; }
            for (int i = 0; i < 21; i++)
            {
                double x = double.Parse(v[i * 3], Inv);
                f.X[i] = cfg.Mirror ? 1 - x : x;
                f.Y[i] = double.Parse(v[i * 3 + 1], Inv);
                f.Z[i] = double.Parse(v[i * 3 + 2], Inv);
            }
            if (p.Length > at + 4)
            {
                string[] w = p[at + 4].Split(',');
                if (w.Length >= 63)
                {
                    f.HasWorld = true;
                    for (int i = 0; i < 21; i++)
                    {
                        double x = double.Parse(w[i * 3], Inv);
                        f.WX[i] = cfg.Mirror ? -x : x;
                        f.WY[i] = double.Parse(w[i * 3 + 1], Inv);
                        f.WZ[i] = double.Parse(w[i * 3 + 2], Inv);
                    }
                }
            }
            return f;
        }

        void OnFrame(string m)
        {
            if (paused || sim != null || calib != null) return;
            HandFrame f = Parse(m.Split('|'), 1);
            frames++; if (f.Present) handFrames++;
            lastFrameAt = f.T;
            engine.Process(f);
        }

        // The hand engine is awake AND a hand has been in view in the last second: the hand steers, the head waits.
        bool HandSteers(double now) { return engine.Armed && now - engine.LastHandT < 1000; }

        // "g|0|aspect"  or  "g|1|aspect|noseX|noseY|faceWidth|blinkLeft|blinkRight|lookUp|lookDown|mouthOpen"
        void OnFace(string m)
        {
            if (paused || sim != null || !cfg.HeadControl) return;
            string[] p = m.Split('|');
            FaceFrame f = new FaceFrame();
            f.T = Now;
            f.Present = p.Length > 10 && p[1] == "1";
            double a = Num(p, 2);
            if (a > 0.2) f.Aspect = a;
            if (f.Present)
            {
                double x = Num(p, 3);
                f.X = cfg.Mirror ? 1 - x : x;
                f.Y = Num(p, 4); f.W = Num(p, 5);
                f.Blink = Math.Min(Num(p, 6), Num(p, 7));
                f.Up = Num(p, 8); f.Down = Num(p, 9); f.Jaw = Num(p, 10);
                if (p.Length > 16)
                {
                    f.HasGaze = true;
                    f.Gx = Num(p, 11); f.Gy = Num(p, 12); f.Bh = Num(p, 13);
                    f.Yaw = Num(p, 14); f.Pitch = Num(p, 15); f.Roll = Num(p, 16);
                }
            }
            faceFrames++; if (f.Present) faceSeen++;
            lastFaceAt = f.T;
            // while the eyes are being calibrated the pictures go to the calibration, and nothing moves or clicks
            if (calib != null) calib.Feed(f);
            else head.Process(f, engine.HandSeen ? engine.Last : null, HandSteers(f.T));
            // Eyes not set up for this camera yet: once a face has sat in view for three seconds, start the calibration (once per run)
            if (!f.Present || !f.HasGaze) faceSteadySince = -1;
            else if (faceSteadySince < 0) faceSteadySince = f.T;
            if (calib == null && !calibOffered && cfg.AutoCalibrate && cfg.EyePointer && cfg.HeadControl && !head.Gaze.Ready && sim == null && FaceSim == null &&
                !cfg.NoInput && !cfg.Hidden && !paused && !engine.Armed && faceSteadySince >= 0 && f.T - faceSteadySince >= 3000 && f.T - lastRealInput >= 2500)
                StartCalibration("itself (eyes not set up yet)");
            if (f.T - lastFaceLog >= 1000)
            {
                lastFaceLog = f.T;
                GazeTracker gz = head.Gaze;
                Log.Write("FACE seen=" + faceSeen + "/" + faceFrames + (!f.Present && p.Length > 5 ? " (tracker returned faces=" + p[3] + " points=" + p[4] + " readings=" + p[5] + ")" : "") + (f.Present ?" width=" + D(f.W) + " eyesShut=" + D(f.Blink) + " up=" + D(f.Up) + " down=" + D(f.Down) + " mouth=" + D(f.Jaw) : "") +
                          (f.HasGaze ? " eye=" + D(f.Gx) + "," + D(f.Gy) + " side=" + D(f.Bh) + " turn=" + D(f.Yaw) + " nod=" + D(f.Pitch) : "") +
                          " headOn=" + head.Awake + (head.HaveBase ? " normalUp=" + D(head.BaseUp) + " normalDown=" + D(head.BaseDown) : "") +
                          (calib != null ? " calibrating=" + calib.State + " dot=" + calib.Dot + " kept=" + calib.SamplesKept : "") +
                          (gz.HasRaw ? " looksAt=" + D(gz.RawX) + "," + D(gz.RawY) + (gz.HasFix ? " restsAt=" + D(gz.FixX) + "," + D(gz.FixY) : "") + " eyeJumps=" + head.EyeJumps : ""));
                faceFrames = 0; faceSeen = 0;
            }
        }

        // ------------------------------------------------------------------ eye calibration

        // The calibration only holds for the camera it was made with (another camera sees the eyes from another place).
        void ApplyGazeModel()
        {
            if (head == null) return;
            bool fits = gazeModel != null && gazeModel.Usable &&
                        (gazeModel.Camera.Length == 0 || camLabel.Length == 0 || string.Equals(gazeModel.Camera, camLabel, StringComparison.OrdinalIgnoreCase));
            GazeModel use = fits ? gazeModel : null;
            if (!ReferenceEquals(head.Gaze.Model, use))
            {
                head.Gaze.Model = use; head.Gaze.Reset();
                Log.Write(use != null ? "EYES calibrated (" + use.When + ", " + CalibView.Quality(use).ToLowerInvariant() + " fit, miss " + D(use.ErrX) + " across " + D(use.ErrY) + " down" + (use.Limited > 0 ? ", head nod held to what a head can do" : "") + ")"
                                      : gazeModel != null ? "EYES calibration is for another camera (" + gazeModel.Camera + "): not used" : "EYES not calibrated");
            }
            UpdateHeadMenu();
        }

        void StartCalibration(string why)
        {
            if (calib != null) return;
            if (!cfg.HeadControl) { cfg.HeadControl = true; cfg.Save(); }
            if (!HeadUsable && FaceSim == null)
            {
                note = faceModel == "missing" ? "Eye calibration needs the face model (see README)" : "Eye calibration could not start (see the log)";
                noteUntil = Now + 4000;
                Log.Write("CALIBRATION not available: face model " + faceModel);
                return;
            }
            if (paused) Resume("eye calibration");
            double now = Now;
            engine.Reset(now); head.Reset(now); act.CancelMove();
            calib = new GazeCalibration();
            calib.Start(now);
            calibNotes = 0; calibOffered = true;
            calibCloseAt = -1;
            if (!cfg.Hidden)
            {
                calibForm = new CalibForm(calib);
                calibForm.Show();
                calibForm.ShowOnTop();
            }
            sentRate = cfg.Fps; Post("rate|" + cfg.Fps);
            sentFace = 1; Post("face|1");
            Log.Write("CALIBRATION started by " + why);
            UpdateHeadMenu();
        }

        void FinishCalibration(double now)
        {
            if (calib.State == GazeCalibration.Phase.Done && calib.Result != null)
            {
                GazeModel m = calib.Result;
                m.Camera = camLabel;
                try { m.Save(gazePath); } catch (Exception ex) { Log.Error("gaze save", ex); }
                // the click and on/off levels, measured on this face instead of guessed
                if (calib.NewBlinkClose >= 0) cfg.BlinkClose = calib.NewBlinkClose;
                else if (cfg.BlinkClose < calib.OpenLevel + 0.12) cfg.BlinkClose = Math.Min(0.95, calib.OpenLevel + 0.15);
                if (calib.NewMouthOpen >= 0) cfg.MouthOpen = calib.NewMouthOpen;
                cfg.Save();
                gazeModel = m;
                ApplyGazeModel();
                Log.Write("CALIBRATION done: " + m.Points + " dots, " + m.Samples + " readings, miss " + D(m.ErrX) + " across " + D(m.ErrY) + " down, eyes open=" + D(calib.OpenLevel) +
                          " shut=" + D(calib.ClosedLevel) + " -> BlinkClose=" + D(cfg.BlinkClose) + ", mouth peak=" + D(calib.MouthPeak) + " -> MouthOpen=" + D(cfg.MouthOpen));
                calibCloseAt = now + 6500;
            }
            else
            {
                Log.Write("CALIBRATION " + calib.State + (calib.FailWhy.Length > 0 ? ": " + calib.FailWhy : ""));
                calibCloseAt = now + (calib.State == GazeCalibration.Phase.Cancelled ? 1200 : 6500);
            }
        }

        void CloseCalibration()
        {
            bool ok = calib != null && calib.State == GazeCalibration.Phase.Done;
            try { if (calibForm != null) { calibForm.Close(); calibForm.Dispose(); } } catch { }
            calibForm = null; calib = null; calibCloseAt = -1;
            sentRate = -1; sentFace = -1;
            double now = Now;
            engine.Reset(now); head.Reset(now);
            if (ok && !paused) { head.Wake(now); Log.Write("HEAD pointer on after calibration"); }
            UpdateHeadMenu();
        }

        void SetEyePointer(bool on)
        {
            cfg.EyePointer = on;
            cfg.Save();
            head.Gaze.Reset();
            UpdateHeadMenu();
            Log.Write("EYE pointer " + (on ? "enabled" : "disabled"));
        }

        void ToggleHead(string why)
        {
            if (paused) return;
            if (!cfg.HeadControl) { cfg.HeadControl = true; cfg.Save(); UpdateHeadMenu(); }
            if (!HeadUsable && FaceSim == null)
            {
                note = faceModel == "missing" ? "Head control needs the face model (see README)" : "Head control could not start (see the log)";
                noteUntil = Now + 4000;
                Log.Write("HEAD pointer not available: face model " + faceModel);
                return;
            }
            head.Toggle(Now);
            Log.Write("HEAD pointer " + (head.Awake ? "on" : "off") + " by " + why);
        }

        void SetHeadControl(bool on)
        {
            cfg.HeadControl = on;
            cfg.Save();
            if (!on) head.Reset(Now);
            UpdateHeadMenu();
            Log.Write("HEAD control " + (on ? "enabled" : "disabled"));
        }

        void UpdateHeadMenu()
        {
            if (miHead != null) miHead.Checked = cfg.HeadControl;
            if (miHeadToggle != null) miHeadToggle.Enabled = cfg.HeadControl;
            if (miEye != null)
            {
                miEye.Checked = cfg.EyePointer;
                miEye.Enabled = cfg.HeadControl;
                miEye.Text = head != null && head.Gaze.Ready ? "Pointer Follows Your Eyes" : "Pointer Follows Your Eyes (Calibrate First)";
            }
            if (miCalib != null) miCalib.Enabled = calib == null;
        }

        // ------------------------------------------------------------------ the real mouse and keyboard win

        void OnRealMouse()
        {
            lastRealInput = Now;
            if (paused) return;
            if (engine.Armed || engine.LeftIsDown || head.Awake || head.LeftIsDown)
            {
                Log.Write("TAKEOVER real mouse");
                engine.OnPhysicalMouse(Now);
                head.OnPhysicalMouse(Now);
                if (sim != null) EndSim("stopped by the real mouse");
            }
        }

        void OnRealKey(int vk)
        {
            lastRealInput = Now;
            if (calib != null)
            {
                // during the eye calibration the only key that matters is Esc: it cancels
                if (vk == Native.VK_ESCAPE && calib.Running) BeginInvoke(new Action(delegate { if (calib != null) calib.Cancel(); }));
                return;
            }
            if (paused) return;
            double now = Now;
            bool active = engine.Armed || engine.LeftIsDown || now - engine.LastActionT < 3000 || head.Awake || head.LeftIsDown;
            engine.OnPhysicalKey(now);
            head.OnPhysicalKey(now);
            if (vk == Native.VK_ESCAPE && active)
            {
                Log.Write("TAKEOVER Esc");
                if (sim != null) EndSim("stopped by Esc");
                // not from inside the keyboard watcher: do it as soon as this key has gone through
                BeginInvoke(new Action(delegate { Pause("Esc"); }));
            }
        }

        // ------------------------------------------------------------------ pause / resume

        public void Pause(string why)
        {
            if (paused) return;
            paused = true;
            engine.Reset(Now);
            head.Reset(Now);
            act.CancelMove();
            Post("run|0");
            camState = "off";
            pausedNoteUntil = Now + 3000;
            Log.Write("PAUSED by " + why);
            UpdateTray();
        }

        public void Resume(string why)
        {
            if (!paused) return;
            paused = false;
            engine.Reset(Now);
            head.Reset(Now);
            camState = "starting";
            sentRate = -1; sentFace = -1;
            Post("run|1");
            Log.Write("RESUMED by " + why);
            UpdateTray();
        }

        void TogglePause(string why) { if (paused) Resume(why); else Pause(why); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyId) { TogglePause("Ctrl+Alt+H"); return; }
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyHeadId) { ToggleHead("Ctrl+Alt+J"); return; }
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == HotkeyCalibId) { StartCalibration("Ctrl+Alt+K"); return; }
            base.WndProc(ref m);
        }

        // ------------------------------------------------------------------ preview window

        void ShowPreview()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (!haveShownAt) { shownAt = new Point(wa.Right - Width - 24, wa.Bottom - Height - 24); haveShownAt = true; }
            if (shownAt.X < wa.Left - Width + 80 || shownAt.X > wa.Right - 80 || shownAt.Y < wa.Top || shownAt.Y > wa.Bottom - 60)
                shownAt = new Point(wa.Right - Width - 24, wa.Bottom - Height - 24);
            Location = shownAt;
            previewShown = true;
            if (!Visible) Show();
            Post("preview|1");
        }

        void HidePreview()
        {
            if (previewShown) { shownAt = Location; haveShownAt = true; }
            previewShown = false;
            // Kept open but off the edge of the screen, so the tracking page keeps running.
            Location = new Point(-32000, -32000);
            if (!Visible) Show();
            Post("preview|0");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePreview(); return; }
            base.OnFormClosing(e);
        }

        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            Log.Write("QUIT");
            try { engine.ReleaseAll(); } catch { }
            try { head.ReleaseAll(); } catch { }
            try { Post("run|0"); } catch { }
            timer.Stop();
            hooks.Dispose();
            if (hotkeyOn) Native.UnregisterHotKey(Handle, HotkeyId);
            if (hotkeyHeadOn) Native.UnregisterHotKey(Handle, HotkeyHeadId);
            if (hotkeyCalibOn) Native.UnregisterHotKey(Handle, HotkeyCalibId);
            try { if (calibForm != null) calibForm.Close(); } catch { }
            tray.Visible = false; tray.Dispose();
            try { marker.Close(); } catch { }
            try { if (pad != null) pad.Close(); } catch { }
            try { if (web != null) web.Dispose(); } catch { }
            Close();
            Application.Exit();
        }

        // ------------------------------------------------------------------ tray

        static ToolStripMenuItem Item(string text, string keys, EventHandler click)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(text, null, click);
            if (keys != null) it.ShortcutKeyDisplayString = keys;
            return it;
        }

        ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.Font = new Font("Segoe UI", 9.5f);
            menu.ShowImageMargin = false; menu.ShowCheckMargin = true;
            miToggle = Item("Pause", "Ctrl+Alt+H", delegate { TogglePause("tray menu"); });
            menu.Items.Add(miToggle);
            menu.Items.Add(Item("Show Camera View", null, delegate { ShowPreview(); Activate(); }));
            miCamera = new ToolStripMenuItem("Camera");
            menu.Items.Add(miCamera);
            menu.Items.Add(new ToolStripSeparator());
            miHead = Item("Head and Eye Control", null, delegate { SetHeadControl(!cfg.HeadControl); });
            menu.Items.Add(miHead);
            miHeadToggle = Item("Turn Head Pointer On", "Ctrl+Alt+J", delegate { ToggleHead("tray menu"); });
            menu.Items.Add(miHeadToggle);
            miEye = Item("Pointer Follows Your Eyes", null, delegate { SetEyePointer(!cfg.EyePointer); });
            menu.Items.Add(miEye);
            miCalib = Item("Calibrate Eyes\u2026", "Ctrl+Alt+K", delegate { StartCalibration("tray menu"); });
            menu.Items.Add(miCalib);
            UpdateHeadMenu();
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item("Gestures and Help", null, delegate { OpenFile("README.md"); }));
            menu.Items.Add(Item("Open Settings File", null, delegate { OpenFile("settings.ini"); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item("Quit Hand Control", null, delegate { Quit(); }));
            RebuildCameraMenu();
            return menu;
        }
        void RebuildCameraMenu()
        {
            if (miCamera == null) return;
            miCamera.DropDownItems.Clear();
            ToolStripMenuItem dflt = new ToolStripMenuItem("Automatic (External Webcam First)", null, delegate { PickCamera(""); });
            dflt.Checked = cfg.Camera.Length == 0;
            miCamera.DropDownItems.Add(dflt);
            foreach (string c in cams)
            {
                string name = c;
                ToolStripMenuItem it = new ToolStripMenuItem(name, null, delegate { PickCamera(name); });
                it.Checked = cfg.Camera.Length > 0 && name.IndexOf(cfg.Camera, StringComparison.OrdinalIgnoreCase) >= 0;
                miCamera.DropDownItems.Add(it);
            }
        }

        void PickCamera(string name)
        {
            cfg.Camera = name;
            cfg.Save();
            SendConfig();
            if (!paused) { Post("run|0"); Post("run|1"); }
            RebuildCameraMenu();
        }

        void OpenFile(string name)
        {
            try { Process.Start("notepad.exe", "\"" + Path.Combine(cfg.Dir, name) + "\""); } catch (Exception ex) { Log.Error("open", ex); }
        }

        void UpdateTray()
        {
            string state = paused ? "paused" : (camState == "error" ? "error" : calib != null ? "calibrating" : (engine.Armed ? "awake" : head.Awake ? "head" : "asleep"));
            if (miHeadToggle != null) miHeadToggle.Text = head.Awake ? "Turn Head Pointer Off" : "Turn Head Pointer On";
            if (state == trayState) return;
            trayState = state;
            Icon old = tray.Icon;
            tray.Icon = Look.TrayIcon(state);
            if (old != null) old.Dispose();
            tray.Text = state == "paused" ? "Hand Control: paused. Click or Ctrl+Alt+H turns it on" :
                        state == "error" ? "Hand Control: camera problem" :
                        state == "calibrating" ? "Hand Control: calibrating your eyes" :
                        state == "head" ? (head.EyesSteer ? "Hand Control: following your eyes and head" : "Hand Control: following your head") :
                        state == "awake" ? "Hand Control: following your hand" : "Hand Control: ready. Show an open hand";
            if (miToggle != null) miToggle.Text = paused ? "Turn On" : "Pause";
        }

        // ------------------------------------------------------------------ about 60 times a second

        void Tick()
        {
            double now = Now;
            double dt = now - lastTick;
            lastTick = now;
            if (dt > 200) dt = 200;

            if (evQuit.WaitOne(0)) { Quit(); return; }
            if (evToggle.WaitOne(0)) TogglePause("command");
            if (evShow.WaitOne(0)) ShowPreview();
            if (evHead.WaitOne(0)) ToggleHead("command");
            if (evCalib.WaitOne(0)) StartCalibration("command");

            if (calib != null)
            {
                calib.Step(now);
                while (calibNotes < calib.Notes.Count) Log.Write("CALIBRATION " + calib.Notes[calibNotes++]);
                if (calib.Beep) { calib.Beep = false; try { System.Media.SystemSounds.Asterisk.Play(); } catch { } }
                if (!calib.Running && calibCloseAt < 0) FinishCalibration(now);
                if (calibForm != null) { calibForm.Invalidate(); calibForm.ShowOnTop(); }
                if (calibCloseAt >= 0 && now >= calibCloseAt) CloseCalibration();
            }

            if (sim != null) StepSim(now);
            else if (!paused && now - lastFrameAt > 400 && engine.HandSeen)
            {
                // the page went quiet (camera stopped, page busy): treat it as "no hand" so nothing stays held
                engine.Process(HandSynth.None(now));
            }
            if (FaceSim != null && now >= faceSimNext)
            {
                // testing: a made-up face steers the real pointer
                faceSimNext = Math.Max(now, faceSimNext + 1000.0 / cfg.Fps);
                FaceFrame ff = FaceSim(now);
                if (ff != null) { ff.T = now; head.Process(ff, null, false); }
            }
            else if (FaceSim == null && !paused && sim == null && now - lastFaceAt > 600 && head.FaceSeen)
            {
                // no word about the face for a while: treat it as "no face" so nothing stays held
                FaceFrame none = new FaceFrame(); none.T = now;
                head.Process(none, null, HandSteers(now));
            }
            act.Tick(dt);

            if (now - lastHud > 90) { lastHud = now; UpdateMarker(now); if (previewShown) SendHud(now); }
            if (now - lastSlow > 500)
            {
                lastSlow = now;
                UpdateTray();
                marker.StayOnTop();
                if (!paused && sim == null && pageReady)
                {
                    int rate = (engine.Armed || now - engine.LastHandT < 3000 || head.Awake || calib != null) ? cfg.Fps : cfg.IdleFps;
                    if (rate != sentRate) { sentRate = rate; Post("rate|" + rate); }
                    // the face is only looked for when the head pointer is wanted, and less often while the hand steers
                    int face = !HeadUsable ? 0 : calib != null ? 1 : HandSteers(now) ? 3 : head.Awake ? 1 : 2;
                    if (face != sentFace) { sentFace = face; Post("face|" + face); }
                }
            }
        }

        string StateWord(double now)
        {
            if (paused) return "paused";
            if (camState == "error") return "error";
            if (sim == null && camState != "ok") return "starting";
            if (!engine.Armed) return "asleep";
            return "awake";
        }

        void UpdateMarker(double now)
        {
            if (quitting) return;
            if (!cfg.Marker) { marker.HideMarker(); return; }
            string st = StateWord(now);
            if (st == "paused")
            {
                if (now < pausedNoteUntil) marker.Set(Look.Grey, "Paused  Ctrl+Alt+H turns it on");
                else marker.HideMarker();
                return;
            }
            if (st == "error") { marker.Set(Look.Red, "Camera problem"); return; }
            if (calib != null) { marker.HideMarker(); return; }
            if (st == "starting") { marker.Set(Look.Grey, "Starting"); return; }
            if (now < noteUntil && note.Length > 0)
            {
                marker.Set(engine.Armed ? Look.Green : head.Awake ? Look.Blue : Look.Orange, note);
                return;
            }
            if (st == "asleep" && head.Awake)
            {
                string h = head.LeftIsDown ? "Holding" : head.EyesClosed ? "Eyes shut" :
                           !head.FaceSeen ? "No face in view" : head.EyesSteer ? "Eye pointer  Long blink clicks" :
                           (cfg.EyePointer && gazeModel == null ? "Head pointer  Ctrl+Alt+K adds your eyes" : "Head pointer  Long blink clicks");
                marker.Set(Look.Blue, h);
                return;
            }
            if (st == "asleep")
            {
                marker.Set(Look.Orange, HeadUsable && faceModel == "ok" && cfg.HeadWake == "mouth" ? "Ready  Open hand, or open your mouth wide" : "Ready  Show an open hand");
                return;
            }
            string what = engine.LeftIsDown ? "Holding" : engine.IslandMode ? "Notch" :
                          engine.Pose == Pose.Point ? "Pointing" : engine.Pose == Pose.Two ? "Scrolling" :
                          engine.Pose == Pose.Open ? "Open hand" : engine.Pose == Pose.Fist ? "Resting  Fist" :
                          engine.HandSeen ? "Hand" : "Hand  Not in view";
            marker.Set(Look.Green, what);
        }

        void SendHud(double now)
        {
            if (quitting) return;
            Features f = engine.Last;
            string pinch = (f != null && engine.HandSeen) ? D(f.PinchI) + "|" + D(f.PinchM) : "|";
            string detail = camState == "error" ? camDetail : "";
            Post("hud|" + StateWord(now) + "|" + engine.Pose + "|" + pinch + "|" + (now < noteUntil ? note : "") + "|" +
                 (engine.LeftIsDown ? 1 : 0) + "|" + (engine.IslandMode ? 1 : 0) + "|" + detail.Replace('|', ' ') + "|" + (hotkeyOn ? 1 : 0));
            // head|enabled|on|faceSeen|waiting for the hand|eyes shut|holding
            Post("head|" + (HeadUsable ? 1 : 0) + "|" + (head.Awake ? 1 : 0) + "|" + (head.FaceSeen ? 1 : 0) + "|" + (head.Suspended ? 1 : 0) + "|" +
                 (head.EyesClosed ? 1 : 0) + "|" + (head.LeftIsDown ? 1 : 0));
        }

        // ------------------------------------------------------------------ testing: sample photos

        void StartImageTest()
        {
            try
            {
                testOut = new StreamWriter(cfg.TestImages, false, Encoding.UTF8);
                string[] files = Directory.GetFiles(Path.Combine(webDir, "test"), "*.jpg");
                testLeft = files.Length;
                StringBuilder sb = new StringBuilder("test");
                foreach (string f in files) sb.Append('|').Append(Path.GetFileName(f));
                Post(sb.ToString());
            }
            catch (Exception ex) { Log.Error("image test", ex); Quit(); }
        }

        // "imgf|name|ms|delegate|g|1|aspect|noseX|noseY|faceWidth|blinkL|blinkR|lookUp|lookDown|mouthOpen"
        void OnImageFace(string[] p)
        {
            if (testOut == null) return;
            string name = p.Length > 1 ? p[1] : "?";
            if (p.Length > 2 && p[2] == "none") testOut.WriteLine(name + ": face not looked for (no face model in the folder)");
            else if (p.Length > 2 && p[2] == "error") testOut.WriteLine(name + ": FACE ERROR " + (p.Length > 3 ? p[3] : ""));
            else if (p.Length > 14 && p[5] == "1")
                testOut.WriteLine(name + ": face found, " + p[2] + " ms on " + p[3] + ", nose at " + D(Num(p, 7)) + "," + D(Num(p, 8)) + ", face width " + D(Num(p, 9)) +
                    ", eyes shut " + D(Num(p, 10)) + " / " + D(Num(p, 11)) + ", looking up " + D(Num(p, 12)) + ", looking down " + D(Num(p, 13)) + ", mouth open " + D(Num(p, 14)) +
                    (p.Length > 20 ? ", eye direction " + D(Num(p, 15)) + " across " + D(Num(p, 16)) + " down, side reading " + D(Num(p, 17)) + ", head turn " + D(Num(p, 18)) + ", nod " + D(Num(p, 19)) + ", tilt " + D(Num(p, 20))
                                   : ", NO eye direction numbers (the face tracker gave no iris points)"));
            else testOut.WriteLine(name + ": no face found (" + (p.Length > 2 ? p[2] : "?") + " ms; tracker returned faces=" + (p.Length > 7 ? p[7] : "?") + ")");
            testOut.Flush();
        }

        // "img|name|ms|delegate|n|aspect|score|lm|world"
        void OnImageResult(string[] p)
        {
            if (testOut == null) return;
            string name = p.Length > 1 ? p[1] : "?";
            if (p.Length > 2 && p[2] == "error") testOut.WriteLine(name + ": ERROR " + (p.Length > 3 ? p[3] : ""));
            else
            {
                HandFrame f = Parse(p, 4);
                if (!f.Present) testOut.WriteLine(name + ": no hand found (" + p[2] + " ms, " + p[3] + ")");
                else
                {
                    Features ft = Features.From(f);
                    testOut.WriteLine(name + ": hand found, score " + D(f.Score) + ", " + p[2] + " ms on " + p[3] + ", read as " + ft.Raw +
                        ", fingers straight " + D(ft.Straight[0]) + " " + D(ft.Straight[1]) + " " + D(ft.Straight[2]) + " " + D(ft.Straight[3]) +
                        ", thumb-index " + D(ft.PinchI) + " (3D " + D(ft.PinchI3) + "), thumb-middle " + D(ft.PinchM) + " (3D " + D(ft.PinchM3) + ")" +
                        ", pinch allowed " + ft.EligI + "/" + ft.EligM + ", size " + D(ft.Size));
                }
            }
            testOut.Flush();
            if (--testLeft <= 0) { testOut.Close(); testOut = null; Quit(); }
        }

        // ------------------------------------------------------------------ testing: made-up hand, real pointer

        public RealWorld World { get { return world; } }
        public Engine Engine { get { return engine; } }
        public RealActions Act { get { return act; } }
        public Hooks Hooks { get { return hooks; } }
        public Settings Cfg { get { return cfg; } }
        public TestPad Pad { get { return pad; } set { pad = value; } }
        public double Clock { get { return Now; } }
        double simNext, faceSimNext;

        public void StartSim(SimScript s)
        {
            sim = s;
            simNext = Now;
            engine.Reset(Now);
            Log.Write("SIM start, " + (s.TotalMs / 1000).ToString("0.0", Inv) + " s");
        }

        void StepSim(double now)
        {
            if (now < simNext) return;
            simNext += 1000.0 / cfg.Fps;
            if (simNext < now) simNext = now;
            HandFrame f = sim.Next(now);
            f.T = now;
            engine.Process(f);
            if (sim.Done) EndSim("finished");
        }

        void EndSim(string why)
        {
            if (sim == null) return;
            sim = null;
            engine.Reset(Now);
            act.CancelMove();
            Log.Write("SIM end: " + why + ". Events seen by the watchers: ours=" + hooks.OurMouseEvents + " real mouse=" + hooks.RealMouseEvents +
                      " real keys=" + hooks.RealKeyEvents + " other injected=" + hooks.OtherInjected + ", sent=" + act.Sent);
            if (SimEnded != null) SimEnded(why);
        }

        public Action<string> SimEnded;
    }
}
