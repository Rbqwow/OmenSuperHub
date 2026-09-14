using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hp.Bridge.Client.SDKs.PerformanceControl.DataStructure;
using HP.Omen.Core.Model.Device.Enums;
using HP.Omen.Core.Model.Device.Models;
using Microsoft.Win32;
using OmenSuperHub.CpuVoltage;
using OmenSuperHub.IccMax;
using static HP.Omen.Core.Model.Device.Models.GraphicsSwitcherHelper;
using static OmenSuperHub.GpuAppManager;
using static OmenSuperHub.OmenHardware;
using LibreComputer = LibreHardwareMonitor.Hardware.Computer;
using LibreHardwareType = LibreHardwareMonitor.Hardware.HardwareType;
using LibreIHardware = LibreHardwareMonitor.Hardware.IHardware;
using LibreISensor = LibreHardwareMonitor.Hardware.ISensor;
using LibreSensorType = LibreHardwareMonitor.Hardware.SensorType;

namespace OmenSuperHub {
  static partial class Program {
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    static int textSize = 40;
    static int countRestore = 0;
    static int alreadyRead = 0, alreadyReadCode = 1000;
    static readonly string[] PresetOrder = { "PresetExtreme", "PresetGpuPriority", "PresetLightUse", "PresetCustom1", "PresetCustom2", "PresetCustom3" };
    static string currentPreset = "PresetCustom1", presetCustom1Name = Strings.PresetCustom1, presetCustom2Name = Strings.PresetCustom2, presetCustom3Name = Strings.PresetCustom3;
    static string fanTable = "cool", fanControl = "auto", tempSensitivity = "high", tppPower = "null", iccMax = "null", acLoadline = "null", cpuPower = "null", tgpPower = "on", ppabPower = "on", dState = "normal", autoStart = "off", customIcon = "original", floatingBar = "off", floatingBarLoc = "left", floatingBarScreen = "", omenKey = OmenKeyActions.Default, omenKeyAppPath = "", omenKeyAppName = "", omenKeyShortcut = "", omenKeyPresetCandidates = "", dataLocalize = "off", appLanguage = "zh-CN", autoFanProtect = "on";
    static volatile bool monitorFan = false;
    static bool skipCheckedUpdate = false; // action 内拦截时置 true，阻止 CreateMenuItem 覆盖勾选
    static bool showCPUTemp = true, showCPUPower = true, showGPUTemp = true, showGPUPower = true;
    static bool powerOnline = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
    static bool monitorCPU = true, monitorGPU = true, isConnectedToNVIDIA = true, prevIsConnectedToNVIDIA = true; // isTwoBytePL4 = false;
    static bool hasNVIDIAGpu; // 启动时一次性检测，硬件状态不会改变
    static bool nvidiaApiAvailable = false; // HP NvidiaApi.dll 可用性，与 NVIDIA 硬件是否存在相互独立
    static string monitorRefreshRate = "low"; // 刷新频率：low=1s, high=0.25s
    static List<int> fanSpeedNow = new List<int> { 20, 20, 0 };
    static float respondSpeed = 0.4f;
    // 进程退出标志：Exit() 首行置位，所有定时器回调与后台任务入口据此立即返回，
    // 避免在资源已释放后继续访问（例如已 Close() 的 libreComputer）。
    static volatile bool _isExiting = false;

    static int? maxCPUTemp = null;
    static int? maxGPUTemp = null;
    static float CPUTemp = 50, GPUTemp = 40, rawTempCPU = 50f, rawTempGPU = 40f;
    static float CPUPower = 0, GPUPower = 0, rawPowerCPU = 0f, rawPowerGPU = 0f;
    static bool rawGotGPU = false;
    static volatile bool tempReady = false;   // 硬件监控首次获取到有效温度后置 true
    static volatile bool cpuTempReady = false; // CPU 温度已初始化给平滑值，允许参与风扇控制
    static volatile bool gpuTempReady = false; // GPU 温度已初始化给平滑值，允许参与风扇控制
    static LibreComputer libreComputer = new LibreComputer() { IsCpuEnabled = true, IsGpuEnabled = true };

    // Cache last written values to avoid unnecessary disk reads/writes
    static string lastCpuText = null, lastGpuText = null, lastFanText = null, pawnIOState = "";
    static string tempDisplayMode = "smoothed"; // 温度显示方式：smoothed=平滑值, raw=原始值
    static int? platformMaxFanSpeed = null; // 平台最大转速（RPM），由LoadDefaultFanConfig获取后缓存
    static SortedDictionary<float, int> CPUTempFanMap = new SortedDictionary<float, int>();
    static SortedDictionary<float, int> GPUTempFanMap = new SortedDictionary<float, int>();
    static System.Threading.Timer fanControlTimer;
    static System.Timers.Timer tooltipUpdateTimer; // Timer for updating tooltip
    static System.Windows.Forms.Timer optimiseTimer;
    static NotifyIcon trayIcon;
    // 内置默认托盘图标的唯一实例。Properties.Resources.smallfan 每次访问都会经 ResourceManager
    // 反序列化出一个新的 Icon（非基元类型资源不缓存）：用它做引用比较恒为 true，且每次访问都
    // 产生一个只能等终结器回收的 HICON。默认图标的赋值与比较一律经由本字段。
    static readonly Icon DefaultTrayIcon = Properties.Resources.smallfan;
    // 上次成功应用到托盘的动态图标及其显示数值（仅 UI 线程写入），用于跳过数值未变化时的重绘与 Shell 通知
    static Icon _lastDynamicIcon;
    static int _lastDynamicIconValue = int.MinValue;
    static FloatingForm floatingForm;
    static ToolStripMenuItem irSensorMenu;
    static ToolStripMenuItem ambientSensorMenu;
    static ToolStripMenuItem pchSensorMenu;
    static ToolStripMenuItem vrSensorMenu;
    static ToolStripMenuItem performanceControlMenu;
    static ToolStripTrackBar fanTrackBar, cpuPowerTrackBar, tppTrackBar, textSizeTrackBar;
    static ToolStripMenuItem fanValueLabel, cpuPowerValueLabel, tppValueLabel, textSizeLabel;

    static bool Is3FanNb = false, isFanCleanSupported = false, isFanLegacyCleanSupported = false;
    static bool isSysInfoMenuOpen = false;
    static string systemSSID, sku, biosVersion;
    static bool supportHotSwitch = false;
    static bool isCPUPowerControlSupported = false, isAmbientSensorSupported = false;
    static DeviceEnums.DeviceType deviceType;
    static string deviceDisplayName;
    static int cycleNumber;
    static PlatformSettings platformSettings;
    static GraphicsSwitcherMode NvGraphicsMode;
    static SynchronizationContext uiContext;
    //static Stopwatch sw = Stopwatch.StartNew();

    [STAThread]
    static void Main(string[] args) {
      //Console.WriteLine($"0.1: {sw.ElapsedMilliseconds}ms");

      // ── 静默重启模式：由任务计划登录触发器调用
      if (args.Length > 0 && args[0] == "--relaunch") {
        // 终止其他已有实例
        var currentId = Process.GetCurrentProcess().Id;
        foreach (var proc in Process.GetProcessesByName("OmenSuperHub")) {
          if (proc.Id == currentId) continue;
          try { proc.Kill(); proc.WaitForExit(3000); } catch { }
        }
        // 启动新实例（不带参数，走正常流程）
        Process.Start(new ProcessStartInfo {
          FileName = Application.ExecutablePath,
          UseShellExecute = true
        });
        return; // 本实例立即退出，不做任何初始化
      }

      bool isNewInstance;
      using (Mutex mutex = new Mutex(true, "MyUniqueAppMutex", out isNewInstance)) {
        if (!isNewInstance) {
          return;
        }

        if (Environment.OSVersion.Version.Major >= 6) {
          SetProcessDPIAware();
        }

        AppDomain.CurrentDomain.UnhandledException += new UnhandledExceptionEventHandler(CurrentDomain_UnhandledException);
        Application.ThreadException += new ThreadExceptionEventHandler(Application_ThreadException);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedAssembly;

        Version version = Assembly.GetExecutingAssembly().GetName().Version;
        string versionString = version.ToString().Replace(".", "");
        alreadyReadCode = new Random(int.Parse(versionString)).Next(1000, 10000);

        // 读取 deviceDisplayName / cycleNumber / deviceType / systemSSID / alreadyRead
        LoadDeviceInfoFromRegistry();
        //Console.WriteLine($"0.2: {sw.ElapsedMilliseconds}ms");
        // 每版本仅显示一次
        if (alreadyRead != alreadyReadCode) {
          string validationResult = Validation(deviceDisplayName);
          if (validationResult == Strings.ValidationUnsupported) {
            var result = MessageBox.Show(Application.OpenForms.OfType<HelpForm>().FirstOrDefault(), Strings.ProductUnsupported, Strings.Warning, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (result != DialogResult.OK)
              return; // 退出程序
          } else if (validationResult == Strings.ValidationUnsupportedHPProduct) {
            var result = MessageBox.Show(Application.OpenForms.OfType<HelpForm>().FirstOrDefault(), Strings.ProductUnsupportedHP, Strings.Warning, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (result != DialogResult.OK)
              return; // 退出程序
          } else if (validationResult == Strings.ValidationOldOmenProduct) {
            var result = MessageBox.Show(Application.OpenForms.OfType<HelpForm>().FirstOrDefault(), Strings.ProductOldOmen, Strings.Warning, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (result != DialogResult.OK)
              return; // 退出程序
          }
        }

        try {
          libreComputer.Open();
        } catch (Exception ex) {
          Logger.Error($"libreComputer.Open failed: {ex.Message}");
        }
        var t1 = Task.Run(() => {
          //Console.WriteLine($"1.1: {sw.ElapsedMilliseconds}ms");
          platformSettings = PerformanceControlHelper.GetPlatformSettings(deviceType.ToString(), sku);
          //Console.WriteLine($"1.2: {sw.ElapsedMilliseconds}ms");

          if (platformSettings != null) {
            currentPreset = "PresetExtreme";
            isCPUPowerControlSupported = true;
          }
          //isCPUPowerControlSupported = IsPowerControlSupported(deviceType); // 似乎不准确
          InitPlatformMaxFanSpeed();
          InitMaxTemp();
        });
        var t2 = Task.Run(() => {
          biosVersion = GetBiosVersion();
        });
        var t3 = Task.Run(InitializeNvidiaCapabilities);
        var t5 = Task.Run(() => NvGraphicsMode = GetGfxMode());
        var t6 = Task.Run(() => {
          SetUnleashMode(); // 固定为释放全部性能模式
          Is3FanNb = IsThreeFanSupported();
        });
        var t7 = Task.Run(() => {
          isFanCleanSupported = IsCleanCreekSupported();
          isFanLegacyCleanSupported = IsLegacyCleanCreekSupported();
        });
        var t8 = Task.Run(() => {
          getOmenKeyTask();
          monitorQuery();
        });
        var t9 = Task.Run(() => {
          SetBrowserEmulationForWebBrowser();
          int irTemp = GetSensorTemperature(0);
          int ambientTemp = GetSensorTemperature(1);
          isAmbientSensorSupported = ambientTemp > 1 && irTemp != ambientTemp;
        });
        //var t10 = Task.Run(() => isTwoBytePL4 = IsTwoBytePL4Supported());

        //Console.WriteLine($"1: {sw.ElapsedMilliseconds}ms");
        Task.WaitAll(t1, t2, t3, t5, t6, t7, t8, t9);
        //Console.WriteLine($"2: {sw.ElapsedMilliseconds}ms");
        UpdateStartupHardwareInfoLog();

        LoadLanguageSetting();  // 必须在 InitTrayIcon 之前，使菜单使用正确语言
        InitTrayIcon();
        uiContext = SynchronizationContext.Current;
        //Console.WriteLine($"3: {sw.ElapsedMilliseconds}ms");

        optimiseTimer = new System.Windows.Forms.Timer();
        optimiseTimer.Interval = 30000;
        optimiseTimer.Tick += (s, e) => {
          if (_isExiting) return;   // 退出期在途 Tick 直接丢弃
          optimiseSchedule();
        };
        optimiseTimer.Start();

        // 立即执行一次
        optimiseSchedule();

        // Main loop to query CPU and GPU temperature every second
        fanControlTimer = new System.Threading.Timer((e) => {
          if (_isExiting) return;   // 退出期在途回调直接返回，避免访问已 Close() 的 libreComputer
          if (fanControl != "auto") return;
          int fanSpeed = GetFanSpeedForTemperature() / 100;
          if (fanSpeed < 0) return;
          int s0, s1;
          lock (fanSpeedNow) { s0 = fanSpeedNow[0]; s1 = fanSpeedNow[1]; }
          if (Math.Abs(fanSpeed - s0) > 1 || Math.Abs(fanSpeed - s1) > 1) {
            SetFanLevel(fanSpeed, fanSpeed, Is3FanNb);
            if (!monitorFan) {
              lock (fanSpeedNow) { fanSpeedNow[0] = fanSpeed; fanSpeedNow[1] = fanSpeed; }
            }
          }
        }, null, 100, 1000);

        // 原先在此创建的 100ms checkFloatingTimer 轮询定时器已废除。
        // OMEN 键动作改由命名管道异步监听 + uiContext.Post 事件驱动派发（见 Program.OmenKey.cs）。

        RestoreConfig();
        RefreshCpuVoltageUi();
        if (IccMaxService.IsIntelPlatform())
          StartIccMaxProbe();
        //Console.WriteLine($"4: {sw.ElapsedMilliseconds}ms");

        if (alreadyRead != alreadyReadCode) {
          HelpForm.Instance.Show();
          alreadyRead = alreadyReadCode;
          SaveConfig("AlreadyRead");
        }

        SystemEvents.PowerModeChanged += new PowerModeChangedEventHandler(OnPowerChange);
        //PrintSystemDesignData();

        //MessageBox.Show($"消息测试", Strings.Hint, MessageBoxButtons.OK, MessageBoxIcon.Warning);

        //trayIcon.BalloonTipTitle = "消息测试";
        //trayIcon.BalloonTipText = $"消息测试";
        //trayIcon.BalloonTipIcon = ToolTipIcon.Warning;
        //trayIcon.ShowBalloonTip(3000);

        //Stopwatch sw = Stopwatch.StartNew();
        //Console.WriteLine($"1: {sw.ElapsedMilliseconds}ms");
        //Console.Error.WriteLine("CRASH: " + $"1: {sw.ElapsedMilliseconds}ms");

        //Platform omenPlatform = DeviceModel.OmenPlatform;
        //Console.WriteLine($"Platform Name: {omenPlatform.Name}");
        //Console.WriteLine($"Display Name: {omenPlatform.DisplayName}");
        //Console.WriteLine($"Features: {string.Join(", ", omenPlatform.Feature ?? new List<string>())}");
        //Console.WriteLine($"IsNVdGPU: {OmenHsaClient.IsNVdGPU}");
        //Console.WriteLine($"IsIntelGPU: {OmenHsaClient.IsIntelGPU}");
        //Console.WriteLine($"IsGpuSupport: {OmenHsaClient.IsGpuSupport}");
        //Console.WriteLine($"IsIntelGraphics: {OmenHsaClient.IsIntelGraphics()}");

        Logger.Info($"version: {version}");
        Application.Run();
      }
    }

    private static void SetBrowserEmulationForWebBrowser() {
      string appName = Process.GetCurrentProcess().ProcessName + ".exe";
      using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_BROWSER_EMULATION", true)) {
        if (key == null) {
          // 如果键不存在则创建
          Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_BROWSER_EMULATION");
          using (var newKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_BROWSER_EMULATION", true)) {
            newKey?.SetValue(appName, 11001, RegistryValueKind.DWord);
          }
        } else {
          key.SetValue(appName, 11001, RegistryValueKind.DWord);
        }
      }
    }

    static string GetBiosVersion() {
      using (var searcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
      using (var collection = searcher.Get())
        foreach (ManagementObject obj in collection)
          return obj["SMBIOSBIOSVersion"]?.ToString() ?? "未知";
      return "未知";
    }

    static string GetCpuModel() {
      using (var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor"))
      using (var collection = searcher.Get())
        foreach (ManagementObject obj in collection)
          return obj["Name"]?.ToString()?.Trim() ?? "未知";
      return "未知";
    }

    private static void UpdateStartupHardwareInfoLog() {
      try {
        string cpuModel;
        try {
          cpuModel = GetCpuModel();
        } catch (Exception ex) {
          cpuModel = "未知";
          Debug.WriteLine($"GetCpuModel for startup log failed: {ex}");
        }

        var gpuNames = GetAllGpuNamesList();
        var entries = new List<KeyValuePair<string, string>> {
          new KeyValuePair<string, string>("Model", deviceDisplayName),
          new KeyValuePair<string, string>("DeviceType", deviceType.ToString()),
          new KeyValuePair<string, string>("SystemSSID", systemSSID),
          new KeyValuePair<string, string>("SKU", sku),
          new KeyValuePair<string, string>("BIOS", biosVersion),
          new KeyValuePair<string, string>("CPU", cpuModel),
          new KeyValuePair<string, string>("GPU", string.Join("; ", gpuNames)),
          new KeyValuePair<string, string>("RAM", GetTotalPhysicalMemoryText()),
          new KeyValuePair<string, string>("OS", $"{Environment.OSVersion.VersionString} {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}")
        };
        Logger.UpdateStartupHeader(entries);
      } catch (Exception ex) {
        // 硬件信息仅用于诊断，不应影响主程序初始化。
        Debug.WriteLine($"UpdateStartupHardwareInfoLog failed: {ex}");
      }
    }

    private static string GetTotalPhysicalMemoryText() {
      try {
        using (var searcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
        using (var collection = searcher.Get()) {
          foreach (ManagementObject obj in collection) {
            ulong bytes = Convert.ToUInt64(obj["TotalPhysicalMemory"]);
            double gib = bytes / 1073741824.0;
            return $"{gib.ToString("F1", CultureInfo.InvariantCulture)} GiB";
          }
        }
      } catch (Exception ex) {
        Debug.WriteLine($"GetTotalPhysicalMemory for startup log failed: {ex}");
      }
      return "未知";
    }

    public static bool HasIntelCpu() {
      try {
        using (var searcher = new ManagementObjectSearcher(
            "root\\CIMV2", "SELECT Manufacturer, Name FROM Win32_Processor")) {
          foreach (var obj in searcher.Get()) {
            string manufacturer = obj["Manufacturer"]?.ToString() ?? "";
            string name = obj["Name"]?.ToString() ?? "";

            // GenuineIntel 是 Intel CPU 的标准制造商字符串
            if (manufacturer.IndexOf("GenuineIntel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0) {
              return true;
            }
          }
        }
      } catch { }
      return false;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr LoadLibrary(string lpFileName);

    private static void InitializeNvidiaCapabilities() {
      try {
        hasNVIDIAGpu = HasNvidiaGpu();
        if (!hasNVIDIAGpu)
          return;

        nvidiaApiAvailable = ExtractAndPreloadNativeDll("NvidiaApi.dll");
        supportHotSwitch = nvidiaApiAvailable;
        if (!nvidiaApiAvailable) {
          Logger.Error("HP NvidiaApi.dll 不可用，已禁用热切换功能；其他 NVIDIA 监控功能保持独立。");
        }
      } catch (Exception ex) {
        // t3 由 Task.WaitAll 等待：任何 NVIDIA 增强功能异常都不能中断主程序启动。
        nvidiaApiAvailable = false;
        supportHotSwitch = false;
        Logger.Error($"NVIDIA 初始化异常已隔离，主程序将继续启动：{ex}");
      }
    }

    private static bool ExtractAndPreloadNativeDll(string dllName) {
      string outputPath = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, dllName));
      long? fileSize = null;
      string fileHash = null;
      int? win32Error = null;

      try {
        var currentAssembly = Assembly.GetExecutingAssembly();

        // 在嵌入资源中查找（资源名通常是 "命名空间.文件名"）
        var resourceName = currentAssembly
            .GetManifestResourceNames()
            .FirstOrDefault(r => r.EndsWith(dllName, StringComparison.OrdinalIgnoreCase));

        if (resourceName == null)
          throw new FileNotFoundException($"嵌入资源中找不到 {dllName}", dllName);

        if (!File.Exists(outputPath)) {
          using (var stream = currentAssembly.GetManifestResourceStream(resourceName)) {
            if (stream == null)
              throw new FileNotFoundException($"无法读取嵌入资源 {resourceName}", resourceName);

            using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None)) {
              stream.CopyTo(fs);
            }
          }
        }

        var fileInfo = new FileInfo(outputPath);
        fileSize = fileInfo.Length;
        using (var stream = new FileStream(outputPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var sha256 = SHA256.Create()) {
          fileHash = BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "");
        }

        // 提前加载，之后 DllImport 会自动复用。
        IntPtr handle = LoadLibrary(outputPath);
        win32Error = handle == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        string diagnostics = $"Path={outputPath}; Size={fileSize.Value} bytes; SHA256={fileHash}; Win32Error={win32Error.Value}";

        if (handle == IntPtr.Zero) {
          Logger.Error($"LoadLibrary 加载 {dllName} 失败。{diagnostics}");
          return false;
        }

        Debug.WriteLine($"LoadLibrary 加载 {dllName} 成功。{diagnostics}");
        return true;
      } catch (Exception ex) {
        string diagnostics = $"Path={outputPath}; Size={(fileSize.HasValue ? fileSize.Value + " bytes" : "N/A")}; SHA256={fileHash ?? "N/A"}; Win32Error={(win32Error.HasValue ? win32Error.Value.ToString() : "N/A")}";
        Logger.Error($"释放或加载 {dllName} 失败。{diagnostics}; Exception={ex}");
        return false;
      }
    }

    private static Assembly ResolveEmbeddedAssembly(object sender, ResolveEventArgs args) {
      var assemblyName = new AssemblyName(args.Name).Name + ".dll";

      var currentAssembly = Assembly.GetExecutingAssembly();

      var resourceName = currentAssembly
          .GetManifestResourceNames()
          .FirstOrDefault(r => r.EndsWith(assemblyName, StringComparison.OrdinalIgnoreCase));

      if (resourceName == null)
        return null;

      using (var stream = currentAssembly.GetManifestResourceStream(resourceName)) {
        if (stream == null)
          return null;

        var buffer = new byte[stream.Length];
        stream.Read(buffer, 0, buffer.Length);

        return Assembly.Load(buffer);
      }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    struct DISPLAY_DEVICE {
      [MarshalAs(UnmanagedType.U4)]
      public int cb;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
      public string DeviceName;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
      public string DeviceString;
      [MarshalAs(UnmanagedType.U4)]
      public DisplayDeviceStateFlags StateFlags;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
      public string DeviceID;
      [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
      public string DeviceKey;
    }

    [Flags()]
    enum DisplayDeviceStateFlags : int {
      /// <summary>The device is part of the desktop.</summary>
      AttachedToDesktop = 0x1,
      MultiDriver = 0x2,
      /// <summary>The device is part of the desktop.</summary>
      PrimaryDevice = 0x4,
      /// <summary>Represents a pseudo device used to mirror application drawing for remoting or other purposes.</summary>
      MirroringDriver = 0x8,
      /// <summary>The device is VGA compatible.</summary>
      VGACompatible = 0x10,
      /// <summary>The device is removable; it cannot be the primary display.</summary>
      Removable = 0x20,
      /// <summary>The device has more display devices.</summary>
      ModesPruned = 0x8000000,
      Remote = 0x4000000,
      Disconnect = 0x2000000
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    static extern bool EnumDisplayDevices(
        string lpDevice,
        uint iDevNum,
        ref DISPLAY_DEVICE lpDisplayDevice,
        uint dwFlags);

    // 判断独显未工作条件
    static void monitorQuery() {
      if (Screen.AllScreens.Length != 1)
        return;
      DISPLAY_DEVICE d = new DISPLAY_DEVICE();
      d.cb = Marshal.SizeOf(d);
      uint deviceNum = 0;

      while (EnumDisplayDevices(null, deviceNum, ref d, 0)) {
        if (d.StateFlags.HasFlag(DisplayDeviceStateFlags.AttachedToDesktop)) {
          if (d.DeviceString.Contains("Intel") || d.DeviceString.Contains("AMD")) {
            isConnectedToNVIDIA = false;
            return;
          }
        }
        deviceNum++;
      }

      isConnectedToNVIDIA = true;
    }

    static void SetCpuMonitorState(bool enable) {
      try { libreComputer.IsCpuEnabled = enable; } catch { }
    }

    static void SetGpuMonitorState(bool enable) {
      try { libreComputer.IsGpuEnabled = enable; } catch { }
    }

    static int flagStart = 0;
    static void optimiseSchedule() {
      // 延时等待风扇恢复响应
      if (flagStart < 5) {
        flagStart++;
        if (fanControl.Contains("max")) {
          SetMaxFanSpeedOn();
        } else if (fanControl.Contains(" RPM")) {
          SetMaxFanSpeedOff();
          int rpmValue = int.Parse(fanControl.Replace(" RPM", "").Trim());
          SetFanLevel(rpmValue / 100, rpmValue / 100, Is3FanNb);
        }
      }

      //定时通信避免功耗锁定
      if (GetFanCount(out bool ocp, out bool otp)) {
        if (ocp || otp) {
          Logger.Info($"BIOS 保护状态 - 过流: {ocp}, 过温: {otp}");
        }
      } else {
        Logger.Error("无法读取 BIOS 保护状态");
      }

      //更新显示器连接到显卡状态
      monitorQuery();
    }

    static void OnPowerChange(object s, PowerModeChangedEventArgs e) {
      // 休眠重新启动
      if (e.Mode == PowerModes.Resume) {
        Logger.Info("系统已恢复启动。");
        GetFanCount(out bool ocp, out bool otp);

        tooltipUpdateTimer.Start();
        countRestore = 3;
      }

      // 检查电源模式是否发生变化
      if (e.Mode == PowerModes.StatusChange) {
        // 获取当前电源连接状态
        var powerLineStatus = SystemInformation.PowerStatus.PowerLineStatus;
        if (powerOnline != (powerLineStatus == PowerLineStatus.Online)) {
          powerOnline = powerLineStatus == PowerLineStatus.Online;
          if (powerOnline) {
            Logger.Info("笔记本已连接到电源。");
            RestorePowerConfig();
          } else {
            Logger.Info("笔记本已断开电源。");
          }
        }
      }
    }

    static void TrayIcon_MouseClick(object sender, MouseEventArgs e) {
      if (e.Button == MouseButtons.Left) {
        ToggleFloatingBar();
      }
    }

    static bool CheckCustomIcon() {
      string currentPath = AppDomain.CurrentDomain.BaseDirectory;
      string iconPath = Path.Combine(currentPath, "custom.ico");
      // 检查图标文件是否存在
      if (File.Exists(iconPath)) {
        return true;
      } else {
        MessageBox.Show(Application.OpenForms.OfType<HelpForm>().FirstOrDefault(), Strings.NoCustomIcon, Strings.Hint, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
      }
    }

    static void SetCustomIcon() {
      string currentPath = AppDomain.CurrentDomain.BaseDirectory;
      string iconPath = Path.Combine(currentPath, "custom.ico");
      // 检查图标文件是否存在
      if (File.Exists(iconPath)) {
        trayIcon.Icon = new Icon(iconPath);
      } else {
        MessageBox.Show(Application.OpenForms.OfType<HelpForm>().FirstOrDefault(), Strings.NoCustomIcon, Strings.Hint, MessageBoxButtons.OK, MessageBoxIcon.Warning);
      }
    }

    // 根据当前监控状态决定动态图标显示内容：
    // CPU监控开 → CPU温度；CPU关GPU开 → GPU温度；均关 → 原版图标（不改 customIcon 设置）
    static void UpdateDynamicIcon() {
      if (customIcon != "dynamic") return;
      if (trayIcon?.ContextMenuStrip != null && trayIcon.ContextMenuStrip.Visible) return;
      if (monitorCPU) {
        GenerateDynamicIconIfChanged((int)CPUTemp);
      } else if (monitorGPU) {
        GenerateDynamicIconIfChanged((int)GPUTemp);
      } else {
        ApplyTrayIconSwapToDefault();
      }
    }

    /// <summary>
    /// 数值未变化且托盘当前显示的仍是上次生成的动态图标时，跳过位图渲染、HICON 创建与
    /// Shell_NotifyIcon 更新（250ms 档下原本每秒执行 4 次）。
    /// </summary>
    static void GenerateDynamicIconIfChanged(int number) {
      var current = trayIcon?.Icon;
      if (number == _lastDynamicIconValue && current != null && ReferenceEquals(current, _lastDynamicIcon))
        return;
      GenerateDynamicIcon(number);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    extern static bool DestroyIcon(IntPtr handle);
    static void GenerateDynamicIcon(int number) {
      // 获取系统推荐的图标尺寸（已适配 DPI）
      Size iconSize = SystemInformation.IconSize;
      int width = iconSize.Width * 2;
      int height = iconSize.Height * 2;

      Icon newIcon = null;
      IntPtr hIcon = IntPtr.Zero;

      try {
        using (Bitmap bitmap = new Bitmap(width, height)) {
          using (Graphics graphics = Graphics.FromImage(bitmap)) {
            graphics.Clear(Color.Transparent);
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

            string text = number.ToString("00");

            using (Font font = new Font("Arial", 45.5f, FontStyle.Bold)) {
              // 测量文本大小
              SizeF textSize = graphics.MeasureString(text, font);

              // 计算居中位置
              float x = (width - textSize.Width) / 2;
              float y = (height - textSize.Height) / 8;

              // 绘制文本
              graphics.DrawString(text, font, Brushes.Tan, x, y);
            }

            // 转换为图标
            hIcon = bitmap.GetHicon();
            // Icon.FromHandle 仅对原生句柄做**弱引用**封装，不复制位图数据。
            // 必须先 Clone() 得到独立托管副本，之后才可安全销毁原始 hIcon，
            // 否则任务栏（Shell）正在引用的底层 HICON 会被提前物理释放，
            // 导致图标花屏或偶发 ArgumentException。
            using (Icon temp = Icon.FromHandle(hIcon))
              newIcon = (Icon)temp.Clone();
          }
        }
      } finally {
        // 副本已独立，此处销毁原始句柄不会影响 newIcon
        if (hIcon != IntPtr.Zero)
          DestroyIcon(hIcon);
      }

      ApplyTrayIconSwap(newIcon, number);
    }

    /// <summary>
    /// 把托盘图标的新图标切回 UI 线程赋值。
    /// NotifyIcon 创建于 UI 主线程，并持有接收 Shell 消息的不可见原生窗口；
    /// 从线程池线程直接赋值 `trayIcon.Icon` 违背 WinForms 线程访问隔离规范。
    /// uiContext 为空或已进入退出流程时安全降级：直接释放新图标并保留旧图标，避免句柄泄漏。
    /// </summary>
    static void ApplyTrayIconSwap(Icon newIcon, int number) {
      if (newIcon == null) return;

      var ctx = uiContext;
      if (_isExiting || ctx == null) {
        newIcon.Dispose();   // 安全降级：释放未被采用的图标，旧图标保持不变
        return;
      }

      ctx.Post(_ => SwapTrayIcon(newIcon, number), null);
    }

    /// <summary>把"切回内置图标"的动作切回 UI 线程执行。</summary>
    static void ApplyTrayIconSwapToDefault() {
      var ctx = uiContext;
      if (_isExiting || ctx == null) return;   // 无新建资源，无需释放
      if (ReferenceEquals(trayIcon?.Icon, DefaultTrayIcon)) return;   // 已是默认图标，无需切回 UI 线程
      ctx.Post(_ => SwapTrayIconToDefault(), null);
    }

    /// <summary>仅在 UI 线程调用：切换到新的动态图标并释放旧图标。</summary>
    static void SwapTrayIcon(Icon newIcon, int number) {
      if (_isExiting || trayIcon == null || newIcon == null) {
        newIcon?.Dispose();   // 未能采用则显式释放，避免句柄泄漏
        return;
      }

      Icon oldIcon = trayIcon.Icon;
      trayIcon.Icon = newIcon;
      _lastDynamicIconValue = number;
      _lastDynamicIcon = newIcon;
      // 旧图标为动态图标或自定义图标（本进程独占）时显式释放；默认图标为共享实例，不得释放
      if (oldIcon != null && !ReferenceEquals(oldIcon, DefaultTrayIcon)) {
        oldIcon.Dispose();
      }
    }

    /// <summary>仅在 UI 线程调用：切回内置图标并释放此前的动态 / 自定义图标。</summary>
    static void SwapTrayIconToDefault() {
      if (_isExiting || trayIcon == null) return;

      Icon oldIcon = trayIcon.Icon;
      if (ReferenceEquals(oldIcon, DefaultTrayIcon)) return;   // 已是默认图标，跳过 Shell 通知
      trayIcon.Icon = DefaultTrayIcon;
      _lastDynamicIcon = null;
      _lastDynamicIconValue = int.MinValue;
      oldIcon?.Dispose();
    }

    static void UpdateTooltip() {
      if (_isExiting) return;   // 退出期在途 Elapsed 回调直接丢弃
      try {
        QueryHardware();
      } catch (Exception ex) {
        Logger.Error($"[UpdateTooltip] QueryHardware 异常: {ex.Message}");
      }

      if (monitorFan)
        fanSpeedNow = GetFanLevel();

      UpdateTrayIconText();
      //Console.WriteLine("UpdateTooltip");

      // 同步数据到本地txt
      SyncDataToTxt();

      UpdateFloatingText();

      if (customIcon == "dynamic")
        UpdateDynamicIcon();

      // Debug/Release模式下可能不支持在非UI线程直接修改MenuItem.Text，因此使用Invoke
      // 同时只有当 SysInfo 菜单处于展开状态时，才去进行耗时的查询和更新操作，以节省资源
      ToolStrip parentStrip = irSensorMenu?.GetCurrentParent();
      if (isSysInfoMenuOpen && parentStrip != null) {
        int irTemp = GetSensorTemperature(0);
        int ambientTemp = GetSensorTemperature(1);
        int pchTemp = GetSensorTemperature(2);
        int vrTemp = GetSensorTemperature(3);
        if (parentStrip.InvokeRequired) {
          parentStrip.Invoke(new System.Action(() => {
            if (irSensorMenu != null) irSensorMenu.Text = $"{Strings.SysIRSensor}: {FormatSensorTemperature(irTemp)}";
            if (ambientSensorMenu != null) ambientSensorMenu.Text = $"{Strings.SysAmbient}: {FormatSensorTemperature(ambientTemp)}";
            if (pchSensorMenu != null) pchSensorMenu.Text = $"{Strings.SysPCH}: {FormatSensorTemperature(pchTemp)}";
            if (vrSensorMenu != null) vrSensorMenu.Text = $"{Strings.SysVR}: {FormatSensorTemperature(vrTemp)}";
          }));
        } else {
          if (irSensorMenu != null) irSensorMenu.Text = $"{Strings.SysIRSensor}: {FormatSensorTemperature(irTemp)}";
          if (ambientSensorMenu != null) ambientSensorMenu.Text = $"{Strings.SysAmbient}: {FormatSensorTemperature(ambientTemp)}";
          if (pchSensorMenu != null) pchSensorMenu.Text = $"{Strings.SysPCH}: {FormatSensorTemperature(pchTemp)}";
          if (vrSensorMenu != null) vrSensorMenu.Text = $"{Strings.SysVR}: {FormatSensorTemperature(vrTemp)}";
        }
      }


      // 从休眠中启动后恢复配置
      if (countRestore > 0) {
        countRestore--;
        if (countRestore == 0) {
          RestoreConfig();
        }
      }
    }

    static void SyncDataToTxt() {
      if (dataLocalize != "on") return;
      System.Threading.Tasks.Task.Run(() => {
        try {
          // 获取程序根目录
          string basePath = AppDomain.CurrentDomain.BaseDirectory;

          // 将浮点数转换为整数并转换为文本
          string cpuText = ((int)Math.Round(CPUTemp)).ToString();
          string gpuText = ((int)Math.Round(GPUTemp)).ToString();
          string fanText;
          // brief lock to avoid potential race on the list
          lock (fanSpeedNow) {
            fanText = ((fanSpeedNow[0] + fanSpeedNow[1]) * 50).ToString();
          }

          // 仅当与上次内存中保存的值不同时才写入磁盘，避免不必要的 I/O
          try {
            if (lastCpuText == null || lastCpuText != cpuText) {
              File.WriteAllText(Path.Combine(basePath, "cpu_temp.txt"), cpuText);
              lastCpuText = cpuText;
            }
          } catch (Exception ex) {
            Logger.Error($"Sync error when writing cpu_temp.txt: {ex.Message}");
          }

          try {
            if (lastGpuText == null || lastGpuText != gpuText) {
              File.WriteAllText(Path.Combine(basePath, "gpu_temp.txt"), gpuText);
              lastGpuText = gpuText;
            }
          } catch (Exception ex) {
            Logger.Error($"Sync error when writing gpu_temp.txt: {ex.Message}");
          }

          try {
            if (lastFanText == null || lastFanText != fanText) {
              File.WriteAllText(Path.Combine(basePath, "fan_rpm.txt"), fanText);
              lastFanText = fanText;
            }
          } catch (Exception ex) {
            Logger.Error($"Sync error when writing fan_rpm.txt: {ex.Message}");
          }

        } catch (Exception ex) {
          // 忽略文件被占用的偶发错误，或者在这里记录日志
          Logger.Error("Sync error: " + ex.Message);
        }
      });
    }

    // 硬件传感器查询
    private static int _isQuerying = 0; // 防重入标志，支持 Interlocked 原子操作
    static int countQuery = 0;
    // 用于风扇查表的平滑温度（受高中低档影响）
    static float smoothedCPUTemp = 50f;
    static float smoothedGPUTemp = 40f;

    static void QueryHardware() {
      // 防止定时器重入：上次查询未完成时直接跳过本次
      if (Interlocked.CompareExchange(ref _isQuerying, 1, 0) != 0)
        return;

      try {
        if (monitorCPU || monitorGPU) {
          foreach (LibreIHardware hw in libreComputer.Hardware) {
            if (hw.HardwareType == LibreHardwareType.Cpu && monitorCPU) {
              try {
                hw.Update();
                foreach (LibreISensor sensor in hw.Sensors) {
                  if (sensor.SensorType == LibreSensorType.Temperature && (sensor.Name.Contains("Package") || sensor.Name.Contains("Tctl/Tdie"))) {
                    if (sensor.Value.HasValue) {
                      rawTempCPU = sensor.Value.Value;
                      if (!cpuTempReady) {
                        smoothedCPUTemp = rawTempCPU;
                        cpuTempReady = true;
                      }
                    }
                  }
                  if (sensor.SensorType == LibreSensorType.Power && sensor.Name.Contains("Package")) {
                    if (sensor.Value.HasValue && sensor.Value.Value < 9999) {
                      rawPowerCPU = sensor.Value.Value;
                    }
                  }
                }
              } catch (Exception ex) {
                Logger.Error($"CPU hw.Update failed: {ex.Message}");
              }
            } else if ((hw.HardwareType == LibreHardwareType.GpuNvidia || (!hasNVIDIAGpu && hw.HardwareType == LibreHardwareType.GpuAmd)) && monitorGPU) {
              try {
                hw.Update();
                bool gotGpuThisTurn = false;
                foreach (LibreISensor sensor in hw.Sensors) {
                  if (sensor.SensorType == LibreSensorType.Temperature && sensor.Name == "GPU Core") {
                    if (sensor.Value.HasValue) {
                      rawTempGPU = sensor.Value.Value;
                      if (!gpuTempReady) {
                        smoothedGPUTemp = rawTempGPU;
                        gpuTempReady = true;
                      }
                    }
                  }
                  if (sensor.SensorType == LibreSensorType.Power && sensor.Name == "GPU Package") {
                    if (sensor.Value.HasValue) {
                      rawPowerGPU = sensor.Value.Value;
                      gotGpuThisTurn = true;
                    } else {
                      rawPowerGPU = -1;
                      gotGpuThisTurn = false;
                    }
                  }
                }
                rawGotGPU = gotGpuThisTurn;
                if (!rawGotGPU) {
                  gpuTempReady = false;
                  GPUTemp = 40;
                  GPUPower = 0;
                }
              } catch (Exception ex) {
                Logger.Error($"GPU hw.Update failed: {ex.Message}");
              }
            }
          }
        }

        if (!tempReady && (cpuTempReady || gpuTempReady)) {
          tempReady = true;
        }

        float tempCPU = rawTempCPU;
        bool getGPU = false;

        if (monitorCPU && cpuTempReady) {
          CPUPower = rawPowerCPU;
        }
        if (monitorGPU) {
          getGPU = rawGotGPU;
          if (getGPU) {
            if ((int)(rawPowerGPU * 10) == 5900)
              GPUPower = 0;
            else
              GPUPower = rawPowerGPU;
          }
        }

        // 每次调用都直接平滑（不再做1s均值），风扇响应速度由respondSpeed本身控制
        if (monitorCPU && cpuTempReady) {
          smoothedCPUTemp = tempCPU * respondSpeed + smoothedCPUTemp * (1.0f - respondSpeed);
        }
        if (monitorGPU && gpuTempReady) {
          smoothedGPUTemp = rawTempGPU * respondSpeed + smoothedGPUTemp * (1.0f - respondSpeed);
        }

        // 根据显示方式决定展示原始值或平滑值
        if (monitorCPU && cpuTempReady)
          CPUTemp = (tempDisplayMode == "raw") ? tempCPU : smoothedCPUTemp;
        if (monitorGPU && gpuTempReady)
          GPUTemp = (tempDisplayMode == "raw") ? rawTempGPU : smoothedGPUTemp;

        int currentMaxCPUTemp = maxCPUTemp ?? 97;
        if (autoFanProtect == "on" && platformMaxFanSpeed.HasValue && monitorCPU && cpuTempReady && smoothedCPUTemp > currentMaxCPUTemp - 2 && fanControl.Contains(" RPM")) {
          // 检查是否满足转速低于平台最大转速80%的条件
          bool fanSpeedCondition = true;
          if (platformMaxFanSpeed.Value > 0) {
            int currentFanSpeed;
            lock (fanSpeedNow) { currentFanSpeed = (fanSpeedNow[0] + fanSpeedNow[1]) * 50; }
            fanSpeedCondition = currentFanSpeed < platformMaxFanSpeed.Value * 0.8;
          }

          if (fanSpeedCondition) {
            // 先切换为降温模式（cool配置）
            fanTable = "cool";
            LoadFanConfig("cool.txt");
            UpdateCheckedState("fanTableGroup", Strings.FanCoolMode);
            SaveConfig("FanTable");

            // 再切换为自动风扇控制
            fanControl = "auto";
            SetMaxFanSpeedOff();
            fanControlTimer.Change(0, 1000);
            UpdateCheckedState("fanControlGroup", Strings.FanAuto);
            SaveConfig("FanControl");

            trayIcon.BalloonTipTitle = Strings.HighTempBalloonTitle;
            trayIcon.BalloonTipText = Strings.HighTempBalloonText(currentMaxCPUTemp, smoothedCPUTemp);
            trayIcon.BalloonTipIcon = ToolTipIcon.Warning;
            trayIcon.ShowBalloonTip(3000);
          }
        }

        if (countQuery <= 5 && monitorGPU)
          countQuery++;

        prevIsConnectedToNVIDIA = isConnectedToNVIDIA;
      } finally {
        // 释放防重入标志
        Interlocked.Exchange(ref _isQuerying, 0);
      }
    }

    // Helper function to calculate fan speed for a specific temperature map
    static int GetFanSpeedForSpecificTemperature(float temperature, SortedDictionary<float, int> tempFanMap) {
      // 字典已按键升序排列，直接线性扫描，O(n) 但 n 极小（通常 3~6 个点）
      float lowerKey = tempFanMap.Keys.First();
      float upperKey = lowerKey;

      foreach (float key in tempFanMap.Keys) {
        if (key <= temperature) lowerKey = key;
        else { upperKey = key; break; }
        upperKey = key; // 如果循环完也没 break，upper == lower == 最大键
      }

      if (lowerKey == upperKey)
        return tempFanMap[lowerKey];

      int lowerSpeed = tempFanMap[lowerKey];
      int upperSpeed = tempFanMap[upperKey];
      float interpolated = lowerSpeed + (upperSpeed - lowerSpeed) * (temperature - lowerKey) / (upperKey - lowerKey);
      return (int)interpolated;
    }

    // 根据 floatingBarScreen 获取目标显示器，找不到时回退主屏幕
    static Screen GetFloatingScreen() {
      if (!string.IsNullOrEmpty(floatingBarScreen)) {
        foreach (var s in Screen.AllScreens) {
          if (s.DeviceName == floatingBarScreen) return s;
        }
      }
      return Screen.PrimaryScreen;
    }

    static readonly object _floatingLock = new object();
    // 显示浮窗
    static void ShowFloatingForm() {
      lock (_floatingLock) {
        if (floatingForm == null || floatingForm.IsDisposed) {
          floatingForm = new FloatingForm(monitorText(), textSize, floatingBarLoc, GetFloatingScreen());
          floatingForm.Show();
        } else {
          floatingForm.BringToFront();
        }
      }
    }

    // 关闭浮窗
    static void CloseFloatingForm() {
      lock (_floatingLock) {
        if (floatingForm != null && !floatingForm.IsDisposed) {
          floatingForm.Close();
          floatingForm.Dispose();
          floatingForm = null;
        }
      }
    }

    // 更新浮窗的文字内容
    static void UpdateFloatingText() {
      FloatingForm form;
      lock (_floatingLock) {
        form = floatingForm;
      }

      if (form == null || form.IsDisposed) return;

      lock (_floatingLock) {
        if (floatingForm == null || floatingForm.IsDisposed) return;
        // debug模式下需取消注释，release模式下需注释以避免打断右键菜单
        // if (floatingForm.InvokeRequired) {
        //  floatingForm.BeginInvoke(new System.Action(() => UpdateFloatingText()));
        //  return;
        // }
        floatingForm.TopMost = true;
        floatingForm.SetText(monitorText(), textSize, floatingBarLoc, GetFloatingScreen());
      }
    }

    //生成监控信息
    static string monitorText() {
      string str = "";
      if (monitorCPU && (showCPUTemp || showCPUPower)) {
        if (cpuTempReady || CPUPower > 0) {
          var cpuParts = new List<string>();
          if (showCPUTemp && cpuTempReady) cpuParts.Add($"{CPUTemp:F1}°C");
          if (showCPUPower && CPUPower > 0) cpuParts.Add($"{CPUPower:F1}W");
          if (cpuParts.Count > 0) str += $"CPU: {string.Join(", ", cpuParts)}";
          else if (pawnIOState == "RUNNING") str += $"CPU: {Strings.MonitorPrepareLabel}";
        } else {
          if (pawnIOState == "RUNNING")
            str += $"CPU: {Strings.MonitorPrepareLabel}";
          else if (pawnIOState.Length > 0)
            str += $"CPU: PawnIO {pawnIOState}";
        }
      }
      if (monitorGPU && (showGPUTemp || showGPUPower)) {
        var gpuParts = new List<string>();
        if (showGPUTemp && gpuTempReady) gpuParts.Add($"{GPUTemp:F1}°C");
        if (showGPUPower && GPUPower > 0) gpuParts.Add($"{GPUPower:F1}W");
        if (gpuParts.Count > 0) {
          if (str.Length > 0) str += "\n";
          str += $"GPU: {string.Join(", ", gpuParts)}";
        } else if (rawPowerGPU < 0) {
          if (str.Length > 0) str += "\n";
          str += $"GPU: {Strings.GpuPoweredOff}";
        } else if (!gpuTempReady) {
          if (str.Length > 0) str += "\n";
          str += $"GPU: {Strings.MonitorPrepareLabel}";
        }
      }
      if (monitorFan) {
        if (str.Length > 0) str += "\n";
        if (Is3FanNb)
          str += $"Fan:  {fanSpeedNow[0] * 100}, {fanSpeedNow[1] * 100}, {fanSpeedNow[2] * 100}";
        else
          str += $"Fan:  {fanSpeedNow[0] * 100}, {fanSpeedNow[1] * 100}";
      }
      if (str.Length == 0) str = Strings.MonitorClosed;
      return str;
    }

    static void RefreshMonitorDisplay() {
      UpdateTrayIconText();
      if (floatingForm != null) {
        floatingForm.SetText(monitorText(), textSize, floatingBarLoc, GetFloatingScreen());
      }
    }

    static string GetPresetDisplayName(string presetKey) {
      switch (presetKey) {
        case "PresetExtreme": return Strings.PresetExtreme;
        case "PresetGpuPriority": return Strings.PresetGpuPriority;
        case "PresetLightUse": return Strings.PresetLightUse;
        case "PresetCustom1": return presetCustom1Name;
        case "PresetCustom2": return presetCustom2Name;
        case "PresetCustom3": return presetCustom3Name;
        default: return presetKey;
      }
    }

    static string GetCurrentPresetDisplayName() {
      return GetPresetDisplayName(currentPreset);
    }

    const int NotifyIconTextLimit = 63;

    static List<string> BuildTrayMonitorLines() {
      var lines = new List<string>();

      if (monitorCPU && (showCPUTemp || showCPUPower)) {
        if (cpuTempReady || CPUPower > 0) {
          var cpuParts = new List<string>();
          if (showCPUTemp && cpuTempReady) cpuParts.Add($"{CPUTemp:F0}°C");
          if (showCPUPower && CPUPower > 0) cpuParts.Add($"{CPUPower:F0}W");
          if (cpuParts.Count > 0) lines.Add($"CPU {string.Join(" ", cpuParts)}");
          else if (pawnIOState == "RUNNING") lines.Add($"CPU {Strings.MonitorPrepareLabel}");
        } else if (pawnIOState == "RUNNING") {
          lines.Add($"CPU {Strings.MonitorPrepareLabel}");
        } else if (pawnIOState.Length > 0) {
          lines.Add($"CPU PawnIO {pawnIOState}");
        }
      }

      if (monitorGPU && (showGPUTemp || showGPUPower)) {
        var gpuParts = new List<string>();
        if (showGPUTemp && gpuTempReady) gpuParts.Add($"{GPUTemp:F0}°C");
        if (showGPUPower && GPUPower > 0) gpuParts.Add($"{GPUPower:F0}W");
        if (gpuParts.Count > 0) lines.Add($"GPU {string.Join(" ", gpuParts)}");
        else if (rawPowerGPU < 0) lines.Add($"GPU {Strings.GpuPoweredOff}");
        else if (!gpuTempReady) lines.Add($"GPU {Strings.MonitorPrepareLabel}");
      }

      if (monitorFan) {
        int fanCount = Is3FanNb ? 3 : 2;
        var fanParts = new List<string>();
        for (int i = 0; i < fanCount; i++)
          fanParts.Add((fanSpeedNow[i] * 100).ToString(CultureInfo.CurrentCulture));
        lines.Add($"Fan {string.Join(" ", fanParts)}");
      }

      if (lines.Count == 0) lines.Add(Strings.MonitorClosed);
      return lines;
    }

    static string EllipsizeUnicode(string value, int maxLength) {
      if (string.IsNullOrEmpty(value) || value.Length <= maxLength) return value ?? "";
      if (maxLength <= 0) return "";
      if (maxLength == 1) return "…";

      int safeEnd = 0;
      int[] elementIndexes = StringInfo.ParseCombiningCharacters(value);
      for (int i = 0; i < elementIndexes.Length; i++) {
        int elementEnd = i + 1 < elementIndexes.Length ? elementIndexes[i + 1] : value.Length;
        if (elementEnd > maxLength - 1) break;
        safeEnd = elementEnd;
      }
      return value.Substring(0, safeEnd) + "…";
    }

    static string FormatTrayIconText(string activePresetLabel, string presetName,
        IList<string> monitorLines, int maxLength) {
      string monitor = string.Join("\n", monitorLines ?? new List<string>());
      if (monitor.Length > maxLength)
        return EllipsizeUnicode(monitor, maxLength);

      string presetLabel = activePresetLabel ?? "";
      string name = presetName ?? "";
      int firstLineMaxLength = maxLength - monitor.Length - 1;

      // 至少需要容纳标签和省略号；否则整行预设信息都省略。
      if (firstLineMaxLength < presetLabel.Length + 1)
        return monitor;

      string fullPresetLine = presetLabel + name;
      if (fullPresetLine.Length <= firstLineMaxLength)
        return fullPresetLine + "\n" + monitor;

      int availableNameLength = firstLineMaxLength - presetLabel.Length;
      string shortenedName = EllipsizeUnicode(name, availableNameLength);
      return presetLabel + shortenedName + "\n" + monitor;
    }

    static void UpdateTrayIconText() {
      if (trayIcon == null) return;

      string presetName = GetCurrentPresetDisplayName();
      string text = FormatTrayIconText(
        Strings.ActivePreset, presetName, BuildTrayMonitorLines(), NotifyIconTextLimit);

      // 最终防线：即使未来格式化逻辑发生变化，也不允许 NotifyIcon.Text 超限。
      text = EllipsizeUnicode(text, NotifyIconTextLimit);
      trayIcon.Text = text;
    }

    /// <summary>
    /// 进程退出生命周期收敛。
    /// 按「停止后台生产者 → 停并释放定时器 → 注销静态事件 → 关闭窗口 →
    /// 销毁托盘图标 → 释放取消令牌源 → 关闭硬件监控」的顺序确定性释放全部资源。
    /// 任一步骤失败均不阻断后续步骤；Application.Exit() 置于 finally 保证必然执行。
    /// </summary>
    static void Exit() {
      if (_isExiting) return;   // 幂等：重复触发（如托盘双击 + 菜单项）不重复收敛
      _isExiting = true;

      try {
        // ① 停止后台生产者：管道监听令牌、XTU WCF 连接与 OMEN 键 WMI 事件订阅
        try { _pipeCts?.Cancel(); } catch { }
        try { CpuVoltageService.Shutdown(); } catch { }
        try { if (OmenKeyActions.UsesPipe(omenKey)) OmenKeyOff(); } catch { }

        // ② 收敛全部定时器（先 Stop 再 Dispose，避免释放后仍有回调在途）
        try { tooltipUpdateTimer?.Stop(); } catch { }
        try { tooltipUpdateTimer?.Dispose(); } catch { }

        try { fanControlTimer?.Change(Timeout.Infinite, Timeout.Infinite); } catch { }
        try { fanControlTimer?.Dispose(); } catch { }

        try { optimiseTimer?.Stop(); } catch { }
        try { optimiseTimer?.Dispose(); } catch { }

        // ③ 注销静态事件：SystemEvents 由系统广播静态维持，未注销会长期附着托管引用链
        try { SystemEvents.PowerModeChanged -= OnPowerChange; } catch { }

        // ④ 关闭窗口实例（悬浮窗 + 帮助页）
        try {
          if (floatingForm != null && !floatingForm.IsDisposed) floatingForm.Close();
          floatingForm?.Dispose();
        } catch { }
        floatingForm = null;

        try {
          foreach (Form form in Application.OpenForms.OfType<HelpForm>().ToArray()) {
            if (!form.IsDisposed) form.Close();
          }
        } catch { }

        // ⑤ 托盘图标：未显式 Dispose 会在通知区域残留“幽灵图标”
        try {
          if (trayIcon != null) {
            trayIcon.Visible = false;
            trayIcon.Dispose();
          }
        } catch { }
        trayIcon = null;

        // ⑥ 释放取消令牌源（内部包装系统等待句柄）
        try { _pipeCts?.Dispose(); } catch { }
        _pipeCts = null;

        // ⑦ 最后关闭硬件监控（此时已无定时器回调会访问它）
        try { libreComputer?.Close(); } catch { }
      } finally {
        Application.Exit();
      }
    }

    static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e) {
      Logger.Error($"CurrentDomain_UnhandledException: {e.ExceptionObject}");
      MessageBox.Show(Application.OpenForms.OfType<HelpForm>().FirstOrDefault(), Strings.CrashMessage);
    }

    static void Application_ThreadException(object sender, ThreadExceptionEventArgs e) {
      Logger.Error($"Application_ThreadException: {e.Exception}");
      MessageBox.Show(Application.OpenForms.OfType<HelpForm>().FirstOrDefault(), Strings.CrashMessage);
    }
  }
}
