# MultiSnip

A lightweight, highly responsive background utility for Windows that reinvents how you take screenshots. MultiSnip allows you to visually select **multiple completely different areas of your screen in a single session**, sequence them in memory, and manually paste them one by one using a **Sequential Clipboard Queue**.

With built-in markup tools, you can highlight, annotate, and snip your screen with zero friction.

---

## 🚀 Key Features

* **Sequential Snipping:** Draw multiple rectangles on your screen. Instead of stitching them into one big image, MultiSnip queues them individually.
* **Auto-Advancing Clipboard (`Ctrl+V`):** When you paste into Discord, Word, or any text field, MultiSnip detects the paste and *automatically* cycles the clipboard to the next snip in your queue.
* **Built-in Markup Tools:** Draw, highlight, blur sensitive information, or erase directly on the frozen screen before confirming your snips.
* **Dynamic Color Palette:** Quickly swap between 9 vibrant colors for the pen and highlighter tools.
* **Always-on-Top Status UI:** A sleek, unobtrusive floating dial keeps you informed of how many snips remain in your current queue.
* **Multi-Monitor Support:** Captures your entire virtual desktop seamlessly.
* **System Tray Resident:** Runs silently in the background with near-zero resource usage until invoked via a global hotkey (`Ctrl+Shift+X`).

---

## 🛠️ Architecture & How It Works

MultiSnip is built using **modern C# 12 and WPF (.NET 8.0+)**, relying heavily on native Win32 API interoperability to bypass framework limitations and achieve sub-millisecond responsiveness.

Here is a breakdown of the core architecture:

### 1. Global Hotkey (`HotkeyManager.cs`)
Uses `RegisterHotKey` via P/Invoke. A hidden, lightweight WPF `HwndSource` window intercepts native `WM_HOTKEY` window messages to wake the application and invoke the screen freeze overlay. 

### 2. Screen Composition (`ScreenCaptureService.cs`)
Invokes native GDI `BitBlt` and `EnumDisplayMonitors` to capture the entire composite virtual desktop instantly without rendering UI lag. 

### 3. Frozen Overlay & Markup (`OverlayWindow.xaml` & `.xaml.cs`)
- Uses a `WindowStyle=None`, completely transparent WPF `Window` overlaying the screens.
- **Dual-Canvas Blurring:** To achieve real-time freehand blur, the app layers a fully blurred clone of the screen underneath a transparent `InkCanvas`. The ink strokes act as a live WPF `VisualBrush` `OpacityMask`, revealing the blurred layer instantly wherever you draw.
- **Compositing Magic:** When the user hits `Enter`, WPF completely flattens the sharp background, the blurred mask layer, the custom bounding boxes (`Rect`), and any vector ink strokes by rendering the live `OverlayCanvas` visual tree down to flat `BitmapSource` snips.

### 4. Low-level Keyboard Hook (`KeyboardHookManager.cs`)
- To detect `Ctrl+V` globally (even when the app isn't focused), it installs a `WH_KEYBOARD_LL` (Low-Level Keyboard Hook) using `SetWindowsHookEx`.
- *Architecture Note:* Windows silently detaches low-level hooks if the callback exceeds ~300ms. To ensure stability, the hook callback does **zero work**—it merely flips a highly volatile `_ctrlVDetected` boolean flag and returns execution to the OS in microseconds.

### 5. Polling Clipboard Monitor (`App.xaml.cs` & `ClipboardQueueManager.cs`)
- A decoupled `DispatcherTimer` periodically polls the `_ctrlVDetected` flag.
- When detected, it pauses, waits 200ms to allow the target application (e.g., Discord) to absorb the active clipboard contents, and then invokes `ClipboardQueueManager`.
- It utilizes the hyper-stable `System.Windows.Forms.Clipboard.SetImage()` to reliably flush native GDI Bitmaps onto the OS clipboard without data-object expiration issues.

---

## 📥 Installation

There are two primary ways to run MultiSnip.

### Option 1: Standalone Executable (Recommended)
You can build MultiSnip into a single, double-clickable `MultiSnip.exe` file.

1. Ensure you have the .NET 8.0+ SDK installed.
2. Clone the repository.
3. Open a terminal in the project directory and run:
   ```powershell
   dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
   ```
4. Navigate to `bin\Release\net8.0-windows\win-x64\publish\`.
5. Run `MultiSnip.exe` (or place a shortcut in your `shell:startup` folder so it runs every time you boot your PC).

### Option 2: Run via CLI Development Server
If you're developing or testing:

1. Open PowerShell in the project directory.
2. Run the application:
   ```powershell
   dotnet run
   ```
3. MultiSnip will silently initialize in your System Tray.

---

## 🎮 Usage Guide

1. **Activate:** Press `Ctrl+Shift+X` globally at any time.
2. **Select & Markup:** Your screen will freeze. 
   - By default, click and drag to draw border regions around what you want to snip.
   - Use the floating toolbar at the top to select the **Pen**, **Highlighter**, or **Blur** tool to mark up the screen. Draw arrows, underline text, or hide sensitive information!
   - A dynamic Color Palette will appear for the Pen and Highlighter to let you customize your drawing color.
   - Make as many snip regions as you want!
3. **Confirm:** Press `Enter`. The overlay will close and a status pill will appear in the bottom right corner (e.g., "3 snips remaining").
4. **Paste:** Go to any application (Discord, Slack, MS Paint) and press `Ctrl+V` to paste. 
5. **Auto-Cycle:** MultiSnip detects the paste and silently readies the *next* snip. Press `Ctrl+V` again to paste the second image, and so on until the queue is exhausted. 

To cancel a session, simply press `Esc` to close the overlay.
