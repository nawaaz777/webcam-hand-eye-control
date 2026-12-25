# Third-party files in this folder

Hand Control's own code is in `src\` and `web\app.js`, `web\index.html`, `web\tick.js`.
These files come from other people and keep their own licences:

| Files | From | Licence |
|---|---|---|
| `web\mediapipe\vision_bundle.mjs`, `vision_wasm_internal.js`, `vision_wasm_internal.wasm` | Google MediaPipe, npm package `@mediapipe/tasks-vision` 1.5.0 | Apache License 2.0 |
| `web\models\hand_landmarker.task` | Google MediaPipe hand landmarker model (`storage.googleapis.com/mediapipe-models`) | Apache License 2.0 |
| `web\models\face_landmarker.task` | Google MediaPipe face landmarker model (`storage.googleapis.com/mediapipe-models`) | Apache License 2.0 |
| `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.WinForms.dll`, `WebView2Loader.dll` | Microsoft, NuGet package `Microsoft.Web.WebView2` 1.0.4443.33 | Microsoft's WebView2 SDK licence, in `WebView2-LICENSE.txt` |

The Apache License 2.0 text is at https://www.apache.org/licenses/LICENSE-2.0.

None of these files were changed. The licence statements above are as their publishers give them;
check the publishers' pages before relying on them for anything beyond personal use.
