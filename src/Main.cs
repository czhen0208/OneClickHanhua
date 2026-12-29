using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly:System.Reflection.AssemblyVersion("10.2.4.0")]
[assembly:System.Reflection.AssemblyFileVersion("10.2.4.0")]
public class TextEntry
{
    public string Status { get; set; }
    public string File { get; set; }
    public string Path { get; set; }
    public string Original { get; set; }
    public string Translation { get; set; }
    public string Kind { get; set; }
    public string Speaker { get; set; }
    public string Context { get; set; }
    public int OccurrenceCount { get; set; }
    public string AllLocations { get; set; }
    public string ReviewNote { get; set; }
}

class MainForm : Form
{
    Panel sidePanel = new Panel();
    Panel contentHost = new Panel();
    RoundedCard topCard = new RoundedCard();
    RoundedCard gridCard = new RoundedCard();
    RoundedCard logCard = new RoundedCard();
    RoundedCard liveCard = new RoundedCard();
    RoundedInput folderInput = new RoundedInput();
    RoundedInput searchInput = new RoundedInput();
    TextBox folderBox;
    TextBox searchBox;
    DoubleBufferedGrid grid = new DoubleBufferedGrid();
    RichTextBox log = new RichTextBox();
    TextBox liveBox = new TextBox();
    Label state = new Label();
    ModernButton enginePill;
    Label logTitle = new Label();
    Label liveTitle = new Label();
    Label sideFooter1 = new Label();
    Label sideFooter2 = new Label();
    StatMetricCard statA = new StatMetricCard();
    StatMetricCard statB = new StatMetricCard();
    StatMetricCard statC = new StatMetricCard();
    SlimProgressBar progressBar = new SlimProgressBar();
    List<SideNavItem> navItems = new List<SideNavItem>();
    SideNavItem navWorkspace, navReview, navRecent, navLibrary;
    ListBox recentSidebarList = new ListBox();
    Label recentSidebarTitle = new Label();
    int sideRecentTop = 0;
    List<RecentProjectItem> recentProjects = RecentHistoryStore.Load();
    string selectedDocFile = "";
    bool showingRecentView = false;
    ModernButton btnChooseExe, btnChooseDir, btnOpenDir;
    ModernButton btnOneClick, btnWriteBack, btnLaunch, btnScan, btnExport, btnStop, btnUninstall;
    ModernButton pillAll, pillTodo, pillDone, pillReview, btnAiProofread, btnAiRetranslate, btnDiscoverHistory;
    Timer taskUiTimer = new Timer();
    DateTime taskStartUtc = DateTime.MinValue;
    string activeTaskName = "";
    string activeTaskDetail = "";
    int taskTickCounter = 0;
    string activeFilterMode = "all";
    BindingList<TextEntry> entries = new BindingList<TextEntry>();
    List<TextEntry> allEntries = new List<TextEntry>();
    Dictionary<string,string> dict = new Dictionary<string,string>();
    bool autoWriteAfterTranslate = false;
    bool translationRunning = false;
    volatile bool cancelRequested = false;
    bool scanRunning = false;
    int scanGeneration = 0;
    Action pendingScanAction = null;
    string scannedRoot = "";
    TranslatorConfig translatorCfg = TranslatorConfig.Load();
    Dictionary<string, string> reviewMap = new Dictionary<string, string>(StringComparer.Ordinal);
    bool reviewFilterOnly = false;
    ModernButton stopBtn;
    readonly object providerSync = new object();
    DateTime googleBlockedUntil = DateTime.MinValue;
    string lastProviderError = "";
    int googleProviderSuccess = 0;
    int memoryProviderSuccess = 0;
    const int PreviewLimit = 5000;
    Dictionary<string,string> runtimeCache = new Dictionary<string,string>();
    Timer runtimeTimer = new Timer();
    bool runtimeOn = false;
    bool runtimeBusy = false;
    bool srpgHookMode = false;
    HashSet<string> manualEditedKeys = new HashSet<string>(StringComparer.Ordinal);
    int ocrRequestSeq = 0;
    string lastOcrRaw = "";
    ulong lastFrameHash = 0;
    IntPtr boundWindow = IntPtr.Zero;
    string selectedExe = "";
    int lastRenPyDialogueBlocks = 0;
    bool lastRenPyLanguageReady = false;
    bool lastRenPyFontReady = false;
    string lastRenPyVerification = "";
    OverlayForm overlay;

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd,int msg,IntPtr wParam,IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    static int S(int px) { return UiPalette.S(px); }
    Label lblPathLabel;

    public MainForm()
    {
        Text = "一键汉化 v1.0 · 多引擎智能汉化工作台";
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        ServicePointManager.DefaultConnectionLimit=16;
        using (var g = CreateGraphics()) UiPalette.DpiScale = Math.Max(1.0f, g.DpiX / 96f);
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        folderBox = folderInput.Inner;
        searchBox = searchInput.Inner;

        var wa = Screen.PrimaryScreen.WorkingArea;
        Width = Math.Min(wa.Width - S(40), S(1320));
        Height = Math.Min(wa.Height - S(40), S(820));
        MinimumSize = new Size(Math.Min(wa.Width - S(40), S(1060)), Math.Min(wa.Height - S(40), S(660)));
        StartPosition = FormStartPosition.CenterScreen;
        // Native Windows frame: crisp system border, subtle shadow, rounded corners on Win11, Snap Assist support
        FormBorderStyle = FormBorderStyle.Sizable;
        BackColor = UiPalette.WindowBg; ForeColor = UiPalette.TextPrimary;
        Font = new Font("Microsoft YaHei UI", 9F);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        FormClosed += delegate { taskUiTimer.Stop(); runtimeTimer.Stop(); Translator10.AbortActiveRequests(); if(overlay!=null && !overlay.IsDisposed) overlay.Close(); };

        taskUiTimer.Interval = 120;
        taskUiTimer.Tick += delegate
        {
            if(!translationRunning && !scanRunning)
            {
                taskUiTimer.Stop();
                progressBar.IsActive = false;
                return;
            }
            progressBar.AdvancePulse();
            taskTickCounter++;
            if(taskTickCounter % 4 == 0) UpdateLiveProgressLabel();
        };

        BuildSidebar();
        BuildWorkspace();

        // 云端接口失败自动降级到本地模型时，必须让用户看见，不再静默
        Translator10.FallbackNotice = AddLog;

        WireDropTree(this);
        Resize += delegate { LayoutWorkspace(); };
        LayoutWorkspace();
        UpdateEngineBadge();
        recentProjects = RecentHistoryStore.RefreshAndDiscover();
        RefreshRecentSidebar();
        if(recentProjects.Count > 0)
            ShowRecentProjectsView(true);
        else
            SetStats("未选择项目", "0 条文本", "请拖入游戏/文本，或点「最近翻译 → 扫描目录补录」");

        // Auto-start local Ollama silently in background on app launch if local model is configured
        Shown += delegate
        {
            var cfgBoot = translatorCfg;
            if(cfgBoot != null && (cfgBoot.UseLocalOnly || cfgBoot.HasLocalEndpoint))
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    Translator10.EnsureLocalOllamaReady(cfgBoot, msg =>
                    {
                        try { if(!IsDisposed && IsHandleCreated) BeginInvoke((Action)delegate { AddLog(msg); }); } catch { }
                    });
                });
            }
        };
    }

    void UpdateEngineBadge()
    {
        if(enginePill == null || enginePill.IsDisposed) return;
        if(translatorCfg.UseLocalOnly)
            enginePill.Text = "纯本地：" + translatorCfg.LocalModel;
        else if(translatorCfg.UseHybrid)
            enginePill.Text = translatorCfg.HasLocalEndpoint ? ("混合：云端+" + translatorCfg.LocalModel) : ("混合省钱：" + translatorCfg.OpenAiModel);
        else if(translatorCfg.UseOpenAi)
            enginePill.Text = translatorCfg.HasLocalEndpoint ? ("双API：云+" + translatorCfg.LocalModel) : ("云端：" + translatorCfg.OpenAiModel);
        else
            enginePill.Text = "通道：Google 免费";
        enginePill.SelectedPill = translatorCfg.UseOpenAi || translatorCfg.UseHybrid || translatorCfg.UseLocalOnly;
        enginePill.Invalidate();
    }

    void BuildSidebar()
    {
        sidePanel.BackColor = UiPalette.SidebarBg;
        var sep = new Panel { Width = 1, Dock = DockStyle.Right, BackColor = UiPalette.Border };
        sidePanel.Controls.Add(sep);

        var brand = new Label { Text = "汉化工作台", Left = S(24), Top = S(20), Width = S(165), Height = S(32), Font = new Font("Microsoft YaHei UI", 15.5F, FontStyle.Bold), ForeColor = UiPalette.TextPrimary };
        enginePill = new ModernButton { Left = S(16), Top = S(58), Width = S(170), Height = S(28), Radius = 14, Tone = ModernButtonTone.Subtle, Font = new Font("Microsoft YaHei UI", 8.2F) };
        enginePill.Click += delegate { OpenTranslatorSettings(); };
        sidePanel.Controls.Add(brand);
        sidePanel.Controls.Add(enginePill);

        int y = S(94), step = S(30);
        navWorkspace = AddSide(sidePanel, "项目工作区", y, true, ShowProjectWorkspace); y += step;
        navReview = AddSide(sidePanel, "校对队列", y, false, ShowReviewQueue); y += step;
        AddSide(sidePanel,"查漏与补翻",y,false,AuditTranslations); y += step;
        navRecent = AddSide(sidePanel, "最近翻译", y, false, delegate { ShowRecentProjectsView(false); }); y += step;
        navLibrary = AddSide(sidePanel, "本地资料库", y, false, SaveAndShowLocalLibrary); y += S(34);

        var secTools = new Label { Text = "引擎与工具", Left = S(24), Top = y, Width = S(140), Height = S(18), Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold), ForeColor = UiPalette.TextMuted };
        sidePanel.Controls.Add(secTools); y += S(20);

        AddSide(sidePanel, "翻译引擎设置", y, false, OpenTranslatorSettings); y += step;
        AddSide(sidePanel, "诊断 XUnity", y, false, RunUnityDiagnostics); y += step;
        AddSide(sidePanel, "术语表编辑", y, false, OpenOrCreateGlossary); y += step;
        AddSide(sidePanel, "导入译文 / TSV", y, false, ImportDict); y += step;
        AddSide(sidePanel, "打包汉化补丁", y, false, ExportPatchZip); y += step;
        AddSide(sidePanel, "联动 LunaTranslator", y, false, LaunchLunaBridge); y += step;
        AddSide(sidePanel, "运行时挂载 / Hook", y, false, StartSrpgHook); y += step;
        AddSide(sidePanel, "手动截图 OCR", y, false, OcrCurrentGame);
        // 「最近翻译」区块紧跟最后一个导航项下方，避免与「手动截图 OCR」重叠或贴得太紧
        sideRecentTop = y + S(30) + S(12);

        recentSidebarTitle.Text = "最近翻译（单击续译）";
        recentSidebarTitle.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold);
        recentSidebarTitle.ForeColor = UiPalette.TextMuted;
        recentSidebarList.BorderStyle = BorderStyle.None;
        recentSidebarList.BackColor = UiPalette.SidebarBg;
        recentSidebarList.ForeColor = UiPalette.TextPrimary;
        recentSidebarList.Font = new Font("Microsoft YaHei UI", 8.2F);
        recentSidebarList.ItemHeight = S(24);
        recentSidebarList.DrawMode = DrawMode.OwnerDrawFixed;
        recentSidebarList.DrawItem += OnDrawRecentSidebarItem;
        recentSidebarList.Click += OnRecentSidebarClicked;
        sidePanel.Controls.Add(recentSidebarTitle);
        sidePanel.Controls.Add(recentSidebarList);

        sideFooter1.Text = "Unity · RPG · Ren'Py · 文本"; sideFooter1.Font = new Font("Segoe UI", 8F); sideFooter1.ForeColor = UiPalette.TextSecondary;
        sideFooter2.Text = "v1.0.0 开源版 · 双API · 生肉直拖"; sideFooter2.Font = new Font("Microsoft YaHei UI", 8F); sideFooter2.ForeColor = UiPalette.TextMuted;
        sidePanel.Controls.Add(sideFooter1);
        sidePanel.Controls.Add(sideFooter2);
        Controls.Add(sidePanel);
    }

    void BuildWorkspace()
    {
        contentHost.BackColor = UiPalette.WindowBg;
        Controls.Add(contentHost);

        // Unified clean top card (Row 1: Path + Pickers | Row 2: Core workflow buttons)
        topCard.FillColor = UiPalette.Surface; topCard.BorderColor = UiPalette.Border;
        lblPathLabel = new Label { Text = "游戏/文本", TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold), ForeColor = UiPalette.TextSecondary, BackColor = Color.Transparent };
        btnChooseExe = MakeBtn("选择文件", ModernButtonTone.Default, ChooseExe);
        btnChooseDir = MakeBtn("选择目录", ModernButtonTone.Default, ChooseDir);
        btnOpenDir = MakeBtn("打开目录", ModernButtonTone.Subtle, OpenDir);

        btnOneClick = MakeBtn("一键汉化", ModernButtonTone.Primary, OneClick);
        btnOneClick.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
        btnWriteBack = MakeBtn("写回游戏", ModernButtonTone.Success, WriteBack);
        btnWriteBack.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
        btnLaunch = MakeBtn("启动游戏", ModernButtonTone.Default, LaunchGame);
        btnLaunch.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold);
        btnScan = MakeBtn("重新扫描", ModernButtonTone.Subtle, ScanProject);
        btnExport = MakeBtn("导出 TSV", ModernButtonTone.Subtle, ExportTsv);
        stopBtn = MakeBtn("停止任务", ModernButtonTone.Danger, RequestCancelTask);
        stopBtn.Enabled = false;
        btnStop = stopBtn;
        btnUninstall = MakeBtn("卸载翻译", ModernButtonTone.Subtle, UninstallTranslation);

        var rowDivider = new Panel { Height = 1, BackColor = UiPalette.GridLine, Tag = "top_div" };
        topCard.Controls.AddRange(new Control[] { lblPathLabel, folderInput, btnChooseExe, btnChooseDir, btnOpenDir, rowDivider, btnOneClick, btnWriteBack, btnLaunch, btnScan, btnExport, btnStop, btnUninstall });
        contentHost.Controls.Add(topCard);

        // Metric cards + slim progress bar
        contentHost.Controls.Add(statA);
        contentHost.Controls.Add(statB);
        contentHost.Controls.Add(statC);
        contentHost.Controls.Add(progressBar);

        // Main table card (with filter pills & rounded search box)
        gridCard.FillColor = UiPalette.Surface; gridCard.BorderColor = UiPalette.Border;
        pillAll = MakePill("全部", "all"); pillAll.SelectedPill = true;
        pillTodo = MakePill("待译", "todo");
        pillDone = MakePill("已译", "done");
        pillReview = MakePill("校对", "review");
        btnAiProofread = MakeBtn("一键 AI 校对", ModernButtonTone.Primary, RunOneClickProofread);
        btnAiProofread.Radius = 13;
        btnAiProofread.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        btnAiRetranslate = MakeBtn("AI 重新翻译", ModernButtonTone.Primary, RunAiRetranslate);
        btnAiRetranslate.Radius = 13;
        btnAiRetranslate.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        btnDiscoverHistory = MakeBtn("扫描目录补录", ModernButtonTone.Primary, ScanFolderForRecentProjects);
        btnDiscoverHistory.Radius = 13;
        btnDiscoverHistory.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
        btnDiscoverHistory.Visible = false;
        searchBox.TextChanged += delegate { ApplyCurrentFilter(); };
        var lblSearch = new Label { Text = "筛选：", TextAlign = ContentAlignment.MiddleRight, ForeColor = UiPalette.TextSecondary, BackColor = Color.Transparent, Tag = "search_lbl" };

        grid.AutoGenerateColumns = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.MultiSelect = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.BackgroundColor = UiPalette.GridRowEven;
        grid.GridColor = UiPalette.GridLine;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = S(36);
        grid.RowTemplate.Height = S(30);
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.ColumnHeadersDefaultCellStyle.BackColor = UiPalette.GridHeaderBg;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = UiPalette.GridHeaderText;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(S(6), 0, S(6), 0);
        grid.DefaultCellStyle.BackColor = UiPalette.GridRowEven;
        grid.DefaultCellStyle.ForeColor = UiPalette.TextPrimary;
        grid.DefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
        grid.DefaultCellStyle.SelectionBackColor = UiPalette.GridSelect;
        grid.DefaultCellStyle.SelectionForeColor = UiPalette.GridSelectText;
        grid.DefaultCellStyle.Padding = new Padding(S(6), S(2), S(6), S(2));
        grid.AlternatingRowsDefaultCellStyle.BackColor = UiPalette.GridRowOdd;

        AddCol("Status", "状态", S(58), 9);
        AddCol("File", "文件 / 场景", S(110), 18);
        AddCol("Path", "位置", S(56), 8);
        AddCol("Original", "原文", S(180), 28);
        AddCol("Translation", "译文（双击可编辑）", S(180), 27);
        AddCol("ReviewNote", "校对提示", S(72), 10);
        grid.CellBeginEdit += OnGridCellBeginEdit;
        grid.CellEndEdit += OnGridCellEdited;
        grid.CellFormatting += OnGridCellFormatting;
        grid.CellDoubleClick += OnGridCellDoubleClick;
        grid.DataSource = entries;

        gridCard.Controls.AddRange(new Control[] { pillAll, pillTodo, pillDone, pillReview, btnAiProofread, btnAiRetranslate, btnDiscoverHistory, lblSearch, searchInput, grid });
        contentHost.Controls.Add(gridCard);

        // Right panel: Log card
        logCard.FillColor = UiPalette.Surface; logCard.BorderColor = UiPalette.Border;
        logTitle.Text = "运行日志"; logTitle.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold); logTitle.ForeColor = UiPalette.TextPrimary; logTitle.BackColor = Color.Transparent;
        log.ReadOnly = true; log.BorderStyle = BorderStyle.None; log.BackColor = UiPalette.InputBg; log.ForeColor = UiPalette.TextPrimary;
        log.Font = new Font("Microsoft YaHei UI", 8.8F); log.WordWrap = true; log.ScrollBars = RichTextBoxScrollBars.Vertical;
        logCard.Controls.Add(logTitle); logCard.Controls.Add(log);
        contentHost.Controls.Add(logCard);

        // Right panel: Live OCR / Diagnostic detail card
        liveCard.FillColor = UiPalette.Surface; liveCard.BorderColor = UiPalette.Border;
        liveTitle.Text = "实时抓取 / XUnity 诊断详情"; liveTitle.Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold); liveTitle.ForeColor = UiPalette.TextPrimary; liveTitle.BackColor = Color.Transparent;
        liveBox.Multiline = true; liveBox.ScrollBars = ScrollBars.Vertical; liveBox.BorderStyle = BorderStyle.None;
        liveBox.BackColor = UiPalette.InputBg; liveBox.ForeColor = UiPalette.TextPrimary; liveBox.Font = new Font("Microsoft YaHei UI", 9.2F);
        liveBox.Text = "提示：\r\n• 拖入游戏 EXE / 文件夹即自动识别引擎并秒速提取\r\n• 翻译每批自动落盘，大退重开自动跳过已完成进度\r\n• 点左侧「诊断 XUnity」可查看钩子、字体与路径体检报告";
        liveCard.Controls.Add(liveTitle); liveCard.Controls.Add(liveBox);
        contentHost.Controls.Add(liveCard);

        // Bottom status strip
        state.ForeColor = UiPalette.TextSecondary;
        state.Font = new Font("Microsoft YaHei UI", 8.6F);
        state.TextAlign = ContentAlignment.MiddleLeft;
        state.Text = "就绪：可拖入游戏 EXE/目录，或直接拖入 JSON / TSV / CSV / XUnity TXT 译文文件。";
        contentHost.Controls.Add(state);
    }

    void LayoutWorkspace()
    {
        int sideW = S(202);
        int cw = Math.Max(S(860), ClientSize.Width);
        int ch = Math.Max(S(560), ClientSize.Height);

        sidePanel.SetBounds(0, 0, sideW, ch);
        int recentTop = sideRecentTop > 0 ? sideRecentTop : S(416);
        int recentAvail = Math.Max(S(70), sidePanel.Height - recentTop - S(52));
        recentSidebarTitle.SetBounds(S(24), recentTop, sideW - S(32), S(18));
        recentSidebarList.SetBounds(S(10), recentTop + S(20), sideW - S(20), Math.Max(S(46), recentAvail - S(20)));
        sideFooter1.SetBounds(S(24), sidePanel.Height - S(46), sideW - S(32), S(18));
        sideFooter2.SetBounds(S(24), sidePanel.Height - S(25), sideW - S(32), S(18));
        contentHost.SetBounds(sideW, 0, cw - sideW, ch);

        int pad = S(16);
        int w = contentHost.Width - pad * 2;
        int y = S(14);

        // Unified Top Card (Row 1 + Divider + Row 2)
        int row1H = S(50), row2H = S(52), topH = row1H + row2H + 1;
        topCard.SetBounds(pad, y, w, topH);

        lblPathLabel.SetBounds(S(14), (row1H - S(24)) / 2, S(68), S(24));
        int bH = S(32), bY = (row1H - bH) / 2;
        int rx = topCard.Width - S(14);
        btnOpenDir.SetBounds(rx - S(82), bY, S(82), bH); rx -= S(90);
        btnChooseDir.SetBounds(rx - S(86), bY, S(86), bH); rx -= S(94);
        btnChooseExe.SetBounds(rx - S(86), bY, S(86), bH); rx -= S(96);
        folderInput.SetBounds(S(86), (row1H - S(32)) / 2, Math.Max(S(180), rx - S(86)), S(32));

        foreach(Control c in topCard.Controls) if(Equals(c.Tag, "top_div")) c.SetBounds(S(12), row1H, topCard.Width - S(24), 1);

        int abH = S(34), abY = row1H + 1 + (row2H - abH) / 2;
        int ax = S(14);
        btnOneClick.SetBounds(ax, abY, S(112), abH); ax += S(122);
        btnWriteBack.SetBounds(ax, abY, S(100), abH); ax += S(110);
        btnLaunch.SetBounds(ax, abY, S(96), abH); ax += S(106);
        btnScan.SetBounds(ax, abY, S(90), abH);

        int ar = topCard.Width - S(14);
        btnUninstall.SetBounds(ar - S(86), abY, S(86), abH); ar -= S(94);
        btnStop.SetBounds(ar - S(88), abY, S(88), abH); ar -= S(96);
        btnExport.SetBounds(ar - S(86), abY, S(86), abH);
        y += topH + S(12);

        // 3 metric cards evenly stretched across full width
        int gap = S(12);
        int metricH = S(54);
        int cardW = (w - gap * 2) / 3;
        statA.SetBounds(pad, y, cardW, metricH);
        statB.SetBounds(pad + cardW + gap, y, cardW, metricH);
        statC.SetBounds(pad + (cardW + gap) * 2, y, w - (cardW + gap) * 2, metricH);
        y += metricH + S(8);

        // Live animated progress bar (always visible across all views)
        int progH = S(22);
        progressBar.SetBounds(pad, y, w, progH);
        y += progH + S(10);

        // Bottom main split area
        int bottomH = S(26);
        int mainH = Math.Max(S(200), contentHost.Height - y - bottomH - S(10));
        int rightW = Math.Max(S(310), Math.Min(S(410), (int)(w * 0.30)));
        int leftW = w - rightW - gap;

        gridCard.SetBounds(pad, y, leftW, mainH);
        int px = S(12), py = S(9), pillH = S(28), pillW = S(56);
        pillAll.SetBounds(px, py, pillW, pillH); px += pillW + S(6);
        pillTodo.SetBounds(px, py, pillW, pillH); px += pillW + S(6);
        pillDone.SetBounds(px, py, pillW, pillH); px += pillW + S(6);
        pillReview.SetBounds(px, py, pillW, pillH); px += pillW + S(10);
        btnAiProofread.SetBounds(px, py, S(106), pillH); px += S(106) + S(6);
        btnAiRetranslate.SetBounds(px, py, S(106), pillH); px += S(106) + S(6);
        btnDiscoverHistory.SetBounds(px, py, S(112), pillH);
        int searchW = Math.Max(S(130), Math.Min(S(240), leftW - px - S(175)));
        searchInput.SetBounds(leftW - searchW - S(12), S(9), searchW, S(28));
        foreach(Control c in gridCard.Controls) if(Equals(c.Tag, "search_lbl")) c.SetBounds(searchInput.Left - S(48), S(11), S(46), S(24));
        int gridTop = S(46);
        grid.SetBounds(1, gridTop, leftW - 2, mainH - gridTop - 2);

        int logH = (int)(mainH * 0.56);
        logCard.SetBounds(pad + leftW + gap, y, rightW, logH);
        logTitle.SetBounds(S(12), S(10), rightW - S(24), S(22));
        log.SetBounds(S(10), S(36), rightW - S(20), logH - S(46));

        int liveH = mainH - logH - gap;
        liveCard.SetBounds(pad + leftW + gap, y + logH + gap, rightW, liveH);
        liveTitle.SetBounds(S(12), S(10), rightW - S(24), S(22));
        liveBox.SetBounds(S(10), S(36), rightW - S(20), liveH - S(46));

        state.SetBounds(pad, contentHost.Height - bottomH - S(4), w, bottomH);
    }

    ModernButton MakeBtn(string text, ModernButtonTone tone, Action click)
    {
        var b = new ModernButton { Text = text, Tone = tone };
        b.Click += delegate { if(click != null) click(); };
        return b;
    }

    ModernButton MakePill(string text, string mode)
    {
        var b = new ModernButton { Text = text, Tone = ModernButtonTone.Subtle, Radius = 12, Font = new Font("Microsoft YaHei UI", 8.3F) };
        b.Click += delegate
        {
            activeFilterMode = mode;
            reviewFilterOnly = (mode == "review");
            UpdateFilterPills();
            ApplyCurrentFilter();
        };
        return b;
    }

    void UpdateFilterPills()
    {
        if(pillAll == null) return;
        pillAll.SelectedPill = activeFilterMode == "all"; pillAll.Invalidate();
        pillTodo.SelectedPill = activeFilterMode == "todo"; pillTodo.Invalidate();
        pillDone.SelectedPill = activeFilterMode == "done"; pillDone.Invalidate();
        pillReview.SelectedPill = activeFilterMode == "review"; pillReview.Invalidate();
    }

    void ApplyCurrentFilter()
    {
        IEnumerable<TextEntry> q = allEntries;
        if(activeFilterMode == "todo") q = q.Where(e => e.Status == "待译" || e.Status == "未译");
        else if(activeFilterMode == "done") q = q.Where(e => e.Status == "已译" || e.Status == "已校对");
        else if(activeFilterMode == "review") q = q.Where(e => !string.IsNullOrWhiteSpace(e.ReviewNote));

        string kw = (searchBox != null ? searchBox.Text : "").Trim();
        if(kw.Length > 0)
        {
            q = q.Where(e =>
                (e.Original != null && e.Original.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) ||
                (e.Translation != null && e.Translation.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) ||
                (e.File != null && e.File.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0));
        }
        BindPreview(q);
    }

    void SetActiveNav(SideNavItem target)
    {
        foreach(var n in navItems) { n.Active = (n == target); n.Invalidate(); }
    }

    void UpdateReviewBadge()
    {
        if(navReview == null) return;
        navReview.BadgeText = "";
        navReview.Invalidate();
    }

    void OnGridCellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
    {
        if(e.RowIndex < 0 || e.ColumnIndex < 0 || e.Value == null) return;
        string col = grid.Columns[e.ColumnIndex].DataPropertyName;
        string val = e.Value.ToString();
        if(col == "Status")
        {
            if(val == "已译" || val == "已校对" || val == "已完成") e.CellStyle.ForeColor = UiPalette.SuccessText;
            else if(val == "跳过") e.CellStyle.ForeColor = UiPalette.TextMuted;
            else if(val == "待校对") e.CellStyle.ForeColor = UiPalette.WarningText;
            else e.CellStyle.ForeColor = UiPalette.Accent;
        }
        else if(col == "ReviewNote" && !string.IsNullOrWhiteSpace(val))
        {
            e.CellStyle.ForeColor = UiPalette.WarningText;
        }
        else if(col == "Translation" && !string.IsNullOrWhiteSpace(val))
        {
            e.CellStyle.ForeColor = Color.FromArgb(15, 81, 50);
        }
    }

    SideNavItem AddSide(Panel p,string text,int top,bool active,Action click)
    {
        var item = new SideNavItem { Text = text, Left = 0, Top = top, Width = S(201), Height = S(30), Active = active };
        item.Click += delegate { if(click != null) click(); };
        p.Controls.Add(item);
        navItems.Add(item);
        return item;
    }
    void AddCol(string prop,string title,int minWidth,float weight)
    {
        var c=new DataGridViewTextBoxColumn();
        c.DataPropertyName=prop; c.HeaderText=title; c.MinimumWidth=minWidth; c.FillWeight=weight;
        c.ReadOnly = (prop != "Translation");
        grid.Columns.Add(c);
    }
    ModernButton CreateStyledButton(string text,int x,int y,int w,int h,Action click,bool primary=false)
    {
        var b = new ModernButton { Text = text, Left = x, Top = y, Width = w, Height = h, Tone = primary ? ModernButtonTone.Primary : ModernButtonTone.Default };
        b.Click += delegate { if(click != null) click(); };
        return b;
    }
    void BeginLiveTask(string taskName, double initialRatio, string detail)
    {
        taskStartUtc = DateTime.UtcNow;
        activeTaskName = taskName ?? "后台任务";
        activeTaskDetail = detail ?? "";
        taskTickCounter = 0;
        progressBar.IsActive = true;
        progressBar.IsStopped = false;
        progressBar.Ratio = initialRatio;
        UpdateLiveProgressLabel();
        taskUiTimer.Start();
    }
    void UpdateLiveTask(double ratio, string detail)
    {
        activeTaskDetail = detail ?? activeTaskDetail;
        progressBar.IsActive = true;
        progressBar.Ratio = ratio;
        UpdateLiveProgressLabel();
    }
    void EndLiveTask(double finalRatio, string finalLabel, bool stopped = false)
    {
        taskUiTimer.Stop();
        progressBar.IsActive = false;
        progressBar.IsStopped = stopped;
        progressBar.Ratio = finalRatio;
        progressBar.LabelText = finalLabel ?? "";
        activeTaskName = "";
        activeTaskDetail = "";
    }
    void UpdateLiveProgressLabel()
    {
        if(!translationRunning && !scanRunning) return;
        var span = taskStartUtc > DateTime.MinValue ? (DateTime.UtcNow - taskStartUtc) : TimeSpan.Zero;
        string elapsed = ((int)span.TotalMinutes).ToString("D2") + ":" + span.Seconds.ToString("D2");
        string prefix = cancelRequested ? "正在立即停止" : ("● " + activeTaskName);
        progressBar.LabelText = prefix + " · " + activeTaskDetail + " · 已耗时 " + elapsed;
    }
    void UpdateStopButton(){ if(stopBtn!=null && !stopBtn.IsDisposed) stopBtn.Enabled = scanRunning || translationRunning || runtimeOn; }
    void RequestCancelTask()
    {
        if(!scanRunning && !translationRunning)
        {
            if(runtimeOn){ StartRuntimeBridge(); UpdateStopButton(); return; }
            AddLog("当前没有运行中的后台任务。");
            return;
        }
        cancelRequested = true;
        if(scanRunning){ scanGeneration++; scanRunning = false; pendingScanAction = null; UpdateStopButton(); }
        Translator10.AbortActiveRequests();
        UpdateLiveProgressLabel();
        AddLog("已发出立即停止指令：正在中止当前网络/本地请求并保留已完成断点（已译内容不会丢失）。");
        state.Text = "正在立即中止请求并保存断点...";
    }
    void OnGridCellBeginEdit(object sender, DataGridViewCellCancelEventArgs e)
    {
        if(translationRunning)
        {
            e.Cancel = true;
            state.Text = "后台翻译/校对进行中，已锁定编辑避免覆盖人工修订（可先点「停止任务」）。";
        }
    }
    void OnGridCellEdited(object sender, DataGridViewCellEventArgs e)
    {
        if(translationRunning) return;
        if(e.RowIndex < 0 || e.RowIndex >= entries.Count) return;
        var item = entries[e.RowIndex];
        if(item == null || string.IsNullOrWhiteSpace(item.Original)) return;
        string tr = (item.Translation ?? "").Trim();
        if(string.IsNullOrWhiteSpace(tr)) return;
        dict[item.Original] = tr;
        manualEditedKeys.Add(item.Original);
        item.Status = "已校对";
        item.ReviewNote = "";
        reviewMap.Remove(item.Original);
        UpdateReviewBadge();
        if(Directory.Exists(Root))
        {
            bool isUnity = Unity10.Is(Root);
            ResumeJournal.AppendBatch(Root, isUnity, new[]{ Tuple.Create(item.Original, tr, "") }, "manual");
        }
        state.Text = "已人工修订并实时写入断点日志：" + (item.Original.Length > 24 ? item.Original.Substring(0, 24) + "…" : item.Original);
    }
    void StyleText(TextBox t){ t.BackColor=UiPalette.InputBg; t.ForeColor=UiPalette.TextPrimary; t.BorderStyle=BorderStyle.FixedSingle; }
    void AddLog(string s)
    {
        if(log == null || log.IsDisposed) return;
        string ts = DateTime.Now.ToString("HH:mm:ss");
        Color msgColor = UiPalette.TextPrimary;
        if(s.Contains("失败") || s.Contains("异常") || s.Contains("错误")) msgColor = UiPalette.Danger;
        else if(s.Contains("提醒") || s.Contains("停止") || s.Contains("警告")) msgColor = UiPalette.WarningText;
        else if(s.Contains("完成") || s.Contains("已安装") || s.Contains("已更新") || s.Contains("已同步")) msgColor = UiPalette.SuccessText;

        if(log.TextLength > 28000) log.Clear();
        log.SelectionStart = log.TextLength;
        log.SelectionLength = 0;
        log.SelectionColor = UiPalette.TextMuted;
        log.AppendText(ts + "  ");
        log.SelectionColor = msgColor;
        log.AppendText((s ?? "").TrimEnd() + "\r\n");
        log.SelectionStart = log.TextLength;
        log.ScrollToCaret();
        state.Text = (s ?? "").Trim();
        Application.DoEvents();
    }
    // 停止时在途批次被中止不算错误；这里只把「停止前」的真实接口错误讲清楚，避免看起来像停止导致的
    void LogLastInterfaceError(BatchRunProgress run, bool cancelled)
    {
        if (run == null || string.IsNullOrWhiteSpace(run.LastError)) return;
        AddLog((cancelled ? "停止前最后一次接口错误（与本次停止无关）：" : "最后接口提示：") + run.LastError);
    }
    void SetStats(string a,string b,string c)
    {
        statA.UpdateMetric("当前项目 / 状态", a, UiPalette.TextPrimary);
        statB.UpdateMetric("提取与翻译进度", b, UiPalette.SuccessText);
        statC.UpdateMetric("缓存 / 校验统计", c, c != null && (c.Contains("失败") || c.Contains("校对")) ? UiPalette.WarningText : UiPalette.Accent);
    }
    string Root { get { return folderBox.Text.Trim(); } }
    void BindPreview(IEnumerable<TextEntry> source)
    {
        entries.RaiseListChangedEvents=false;
        entries.Clear();
        foreach(var e in source.Take(PreviewLimit)) entries.Add(e);
        entries.RaiseListChangedEvents=true; entries.ResetBindings();
    }
    void SetProjectStats()
    {
        int total = allEntries.Count;
        int done = allEntries.Count(x => !string.IsNullOrWhiteSpace(x.Translation));
        if(!translationRunning && !scanRunning)
        {
            double r = total > 0 ? (double)done / total : 0.0;
            int pct = total > 0 ? (int)(done * 100L / total) : 0;
            progressBar.IsStopped = false;
            progressBar.Ratio = r;
            progressBar.LabelText = total > 0 ? ("当前项目翻译进度：" + done + " / " + total + " (" + pct + "%)") : "";
        }
        UpdateReviewBadge();
        SetStats(string.IsNullOrWhiteSpace(Root) ? "未选择项目" : Path.GetFileName(Root),
            total > 0 ? ("已译 " + done + " / " + total + " 条") : "0 条文本",
            "缓存 " + dict.Count + " / 校对 " + reviewMap.Count);
    }

    void UpdateGridActionButtons()
    {
        if(btnAiProofread != null) btnAiProofread.Visible = !showingRecentView;
        if(btnAiRetranslate != null) btnAiRetranslate.Visible = !showingRecentView;
        if(btnDiscoverHistory != null) btnDiscoverHistory.Visible = showingRecentView;
    }

    void ShowProjectWorkspace()
    {
        showingRecentView = false;
        UpdateGridActionButtons();
        SetActiveNav(navWorkspace);
        activeFilterMode = "all";
        reviewFilterOnly = false;
        UpdateFilterPills();
        if(allEntries.Count>0){ ApplyCurrentFilter(); SetProjectStats(); state.Text="项目工作区：完整数据 "+allEntries.Count+" 条，预览前 "+Math.Min(PreviewLimit,allEntries.Count)+" 条。"; }
        else if(Directory.Exists(Root)) ScanProject();
        else { entries.Clear(); if(!translationRunning && !scanRunning){ progressBar.IsStopped = false; progressBar.Ratio = 0; progressBar.LabelText = ""; } SetStats("未选择项目","0 条文本","请拖入游戏 EXE / 目录 / 生肉文本"); state.Text="项目工作区：等待选择游戏或文本。"; }
    }
    void ShowRecentProjectsView(bool silent = false)
    {
        showingRecentView = true;
        UpdateGridActionButtons();
        SetActiveNav(navRecent);
        recentProjects = RecentHistoryStore.RefreshAndDiscover();
        RefreshRecentSidebar();
        var rows = new List<TextEntry>();
        foreach(var rp in recentProjects)
        {
            string st = rp.Total > 0 && rp.Remaining == 0 ? (rp.Review > 0 ? "待校对" : "已完成") : "未翻完";
            rows.Add(new TextEntry
            {
                Status = st,
                File = rp.Name,
                Path = rp.Percent + "%",
                Original = rp.TargetPath,
                Translation = rp.Done + " / " + rp.Total + (rp.Remaining > 0 ? ("（剩 " + rp.Remaining + " 条）") : (rp.Review > 0 ? ("（待校对 " + rp.Review + " 条）") : "（全部完成）")),
                ReviewNote = rp.Review > 0 ? ("校对" + rp.Review + " · " + rp.UpdatedAt) : rp.UpdatedAt,
                Kind = "recent"
            });
        }
        BindPreview(rows);
        int unfinished = recentProjects.Count(x => x.Remaining > 0);
        int needReview = recentProjects.Count(x => x.Remaining == 0 && x.Review > 0);
        string summary = unfinished > 0
            ? (unfinished + " 个未翻完" + (needReview > 0 ? (" · " + needReview + " 个待校对") : "") + "（双击续译）")
            : (needReview > 0 ? (needReview + " 个待校对（双击打开）") : "全部已完成");
        if(!translationRunning && !scanRunning)
        {
            int sumTotal = recentProjects.Sum(x => x.Total);
            int sumDone = recentProjects.Sum(x => x.Done);
            double r = sumTotal > 0 ? (double)sumDone / sumTotal : 0;
            progressBar.IsStopped = false;
            progressBar.Ratio = r;
            progressBar.LabelText = recentProjects.Count > 0
                ? ("最近翻译总览：共 " + recentProjects.Count + " 个项目 · 未翻完 " + unfinished + " · 待校对 " + needReview + "（双击任意行立即继续）")
                : "暂无历史记录：可直接拖入游戏/文本，或点「扫描目录补录」一键发现以前翻过的游戏";
        }
        SetStats("最近翻译总览", recentProjects.Count + " 个项目", summary);
        state.Text = "最近翻译：双击任意一行立即续译；点「扫描目录补录」可自动发现硬盘里以前翻译过的游戏！";
        if(!silent) AddLog("已打开最近翻译列表：共 " + recentProjects.Count + " 项（未翻完 " + unfinished + " 项，待校对 " + needReview + " 项）。");
    }
    void ScanFolderForRecentProjects()
    {
        using(var d = new FolderBrowserDialog())
        {
            d.Description = "选择存放游戏的根目录（如 D:\\Games），自动发现里面所有以前翻译过的游戏及进度：";
            if(d.ShowDialog(this) != DialogResult.OK) return;
            int n = RecentHistoryStore.ScanFolderForTranslatedProjects(d.SelectedPath);
            ShowRecentProjectsView(true);
            AddLog("目录扫描完成（" + d.SelectedPath + "）：共发现/同步 " + n + " 个已翻译项目。");
            if(n == 0) MessageBox.Show(this, "在该目录下未发现包含汉化进度/词典的游戏文件夹。\r\n提示：也可以直接把游戏文件夹或 EXE 拖进窗口。", "扫描完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
    void RefreshRecentSidebar()
    {
        recentProjects = RecentHistoryStore.SortPriority(RecentHistoryStore.Load());
        if(navRecent != null)
        {
            navRecent.BadgeText = "";
            navRecent.Invalidate();
        }
        if(recentSidebarList == null || recentSidebarList.IsDisposed) return;
        recentSidebarList.BeginUpdate();
        recentSidebarList.Items.Clear();
        foreach(var rp in recentProjects.Take(10)) recentSidebarList.Items.Add(rp);
        recentSidebarList.EndUpdate();
    }
    void OnDrawRecentSidebarItem(object sender, DrawItemEventArgs e)
    {
        if(e.Index < 0 || e.Index >= recentSidebarList.Items.Count) return;
        var rp = recentSidebarList.Items[e.Index] as RecentProjectItem;
        if(rp == null) return;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        using(var bg = new SolidBrush(sel ? UiPalette.AccentSoftBg : UiPalette.SidebarBg))
            e.Graphics.FillRectangle(bg, e.Bounds);
        string tag = rp.Remaining > 0 ? (rp.Percent + "%") : (rp.Review > 0 ? ("校" + rp.Review) : "完");
        Color tagColor = rp.Remaining > 0 ? UiPalette.Accent : (rp.Review > 0 ? UiPalette.WarningText : UiPalette.SuccessText);
        var tagRect = new Rectangle(e.Bounds.Left + S(14), e.Bounds.Top, S(38), e.Bounds.Height);
        var nameRect = new Rectangle(e.Bounds.Left + S(56), e.Bounds.Top, e.Bounds.Width - S(60), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, tag, new Font("Microsoft YaHei UI", 7.6F, FontStyle.Bold), tagRect, tagColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, rp.Name, new Font("Microsoft YaHei UI", 8.1F), nameRect, sel ? UiPalette.AccentSoftText : UiPalette.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }
    void OnRecentSidebarClicked(object sender, EventArgs e)
    {
        var rp = recentSidebarList.SelectedItem as RecentProjectItem;
        if(rp == null || string.IsNullOrWhiteSpace(rp.TargetPath)) return;
        OpenRecentItem(rp.TargetPath);
    }
    void OnGridCellDoubleClick(object sender, DataGridViewCellEventArgs e)
    {
        if(!showingRecentView || e.RowIndex < 0 || e.RowIndex >= entries.Count) return;
        var row = entries[e.RowIndex];
        if(row != null && row.Kind == "recent" && !string.IsNullOrWhiteSpace(row.Original))
            OpenRecentItem(row.Original);
    }
    void OpenRecentItem(string targetPath)
    {
        if(translationRunning){ AddLog("正在翻译中，请先点「停止任务」再切换项目。"); return; }
        showingRecentView = false;
        UpdateGridActionButtons();
        SetActiveNav(navWorkspace);
        if(File.Exists(targetPath) && DocTranslator.IsSupportedDocExt(targetPath)) SetSingleDocumentPath(targetPath, true);
        else if(Directory.Exists(targetPath) || File.Exists(targetPath)) SetProjectPath(targetPath, true);
        else MessageBox.Show(this, "该项目路径已移动或不存在：\r\n" + targetPath);
    }
    void RecordCurrentProject()
    {
        try
        {
            string target = !string.IsNullOrEmpty(selectedDocFile) ? selectedDocFile : Root;
            if(string.IsNullOrWhiteSpace(target)) return;
            bool isDoc = !string.IsNullOrEmpty(selectedDocFile);
            bool isUnity = !isDoc && Unity10.Is(Root);
            int total = isUnity ? allEntries.Count(x => Nani.Safe(x.Original)) : allEntries.Count;
            int done = isUnity ? allEntries.Count(x => Nani.Pair(x.Original, x.Translation)) : allEntries.Count(x => !string.IsNullOrWhiteSpace(x.Translation));
            string kind = isDoc ? "文本/字幕" : (isUnity ? "Unity" : (IsRenPy() ? "Ren'Py" : "RPG/通用"));
            string name = Path.GetFileName(target);
            RecentHistoryStore.Record(target, name, kind, total, done, reviewMap.Count);
            RefreshRecentSidebar();
        }
        catch { }
    }
    void ShowReviewQueue()
    {
        showingRecentView = false;
        UpdateGridActionButtons();
        SetActiveNav(navReview);
        activeFilterMode = "review";
        reviewFilterOnly = true;
        UpdateFilterPills();
        var flagged = allEntries.Where(e => !string.IsNullOrWhiteSpace(e.ReviewNote)).ToList();
        BindPreview(flagged);
        SetStats("校对队列", flagged.Count + " 条待复核", "点「一键 AI 校对」自动精修");
        state.Text = flagged.Count > 0
            ? "校对队列：共 " + flagged.Count + " 条待复核（可点「一键 AI 校对」带上下文自动修，或双击译文列手改）。"
            : "校对队列为空：当前没有高风险误译或占位符告警条目。";
        AddLog("已切换到校对队列：" + flagged.Count + " 条。");
    }
    void RunOneClickProofread()
    {
        if(translationRunning || scanRunning){ AddLog("当前有后台任务正在运行，请稍候或先点「停止任务」。"); return; }
        if(!Directory.Exists(Root) || allEntries.Count == 0){ MessageBox.Show(this, "请先拖入游戏并完成扫描。"); return; }
        var flagged = allEntries.Where(e => !string.IsNullOrWhiteSpace(e.ReviewNote)).ToList();
        if(flagged.Count == 0){ MessageBox.Show(this, "当前校对队列为空，没有需要 AI 校对的条目！"); return; }
        if(!translatorCfg.HasOpenAiEndpoint && !translatorCfg.HasLocalEndpoint && !translatorCfg.UseLocalOnly)
        {
            MessageBox.Show(this, "一键 AI 校对需要至少配置一个云端或本地大模型，即将为你打开「翻译引擎设置」。", "需要配置大模型", MessageBoxButtons.OK, MessageBoxIcon.Information);
            OpenTranslatorSettings();
            if(!translatorCfg.HasOpenAiEndpoint && !translatorCfg.HasLocalEndpoint && !translatorCfg.UseLocalOnly) return;
        }
        string proofDesc = translatorCfg.UseLocalOnly
            ? ("本地无审查模型【" + translatorCfg.LocalModel + "】")
            : ("云端【" + translatorCfg.OpenAiModel + "】" + (translatorCfg.HasLocalEndpoint ? (" + 本地【" + translatorCfg.LocalModel + "】自动接管 400 敏感句") : ""));
        if(MessageBox.Show(this, "将把校对队列中的 " + flagged.Count + " 条高风险误译（附带每条场景与前后文）交由 " + proofDesc + " 一键精校。\n• 遇云端 400 审核拦截自动二分救出正常句，敏感句无缝交由本地模型无审查处理\n• 校对完成后自动写回词典（游戏中按 Alt+R 立即生效）\n\n是否立即开始？", "一键 AI 校对", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        string root = Root;
        bool isUnity = Unity10.Is(root);
        var mapSnap = new Dictionary<string, string>(dict, StringComparer.Ordinal);
        var revSnap = new Dictionary<string, string>(reviewMap, StringComparer.Ordinal);
        var cfgSnap = translatorCfg;

        cancelRequested = false;
        translationRunning = true;
        UpdateStopButton();
        string proofModelTag = cfgSnap.UseLocalOnly ? cfgSnap.LocalModel : (cfgSnap.OpenAiModel + (cfgSnap.HasLocalEndpoint ? ("+" + cfgSnap.LocalModel) : ""));
        BeginLiveTask("AI 校对 (" + proofModelTag + ")", 0.0, "0 / " + flagged.Count + "（正在请求模型...）");
        AddLog("开始一键 AI 校对：共 " + flagged.Count + " 条（模型：" + proofModelTag + "，带场景前后文）。");

        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            DateTime lastUi = DateTime.MinValue;
            BatchRunProgress run = Translator10.RunAiProofread(
                root, isUnity, flagged, mapSnap, revSnap, cfgSnap,
                () => cancelRequested,
                p =>
                {
                    if((DateTime.UtcNow - lastUi).TotalMilliseconds < 300 && !p.Cancelled) return;
                    lastUi = DateTime.UtcNow;
                    int pct = p.TotalUnique > 0 ? (int)(p.SessionDone * 100L / p.TotalUnique) : 100;
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            double r = p.TotalUnique > 0 ? (double)p.SessionDone / p.TotalUnique : 1.0;
                            UpdateLiveTask(r, p.SessionDone + " / " + p.TotalUnique + " (" + pct + "%) · 精校 " + p.SessionOk + " · [" + (p.CurrentScene ?? "") + "]");
                            if(!showingRecentView)
                                SetStats("AI 校对 (" + pct + "%)", "已精校 " + p.SessionOk + "/" + p.TotalUnique, "保留原译 " + p.SessionFail + " / 剩余校对 " + p.ReviewCount);
                            state.Text = "正在带上下文 AI 精校 [" + (p.CurrentScene ?? "") + "]：" + p.SessionDone + "/" + p.TotalUnique;
                        });
                    }
                    catch { }
                });
            try { ExportLunaRengongJson(root, mapSnap); } catch { }

            try
            {
                BeginInvoke((Action)delegate
                {
                    translationRunning = false;
                    bool wasCancelled = cancelRequested || (run != null && run.Cancelled);
                    cancelRequested = false;
                    UpdateStopButton();
                    if(Root != root) return;
                    foreach(var kv in mapSnap) dict[kv.Key] = kv.Value;
                    reviewMap = revSnap;
                    foreach(var e in allEntries)
                    {
                        string t;
                        if(dict.TryGetValue(e.Original, out t) && !string.IsNullOrWhiteSpace(t))
                        {
                            if(e.Translation != t && !reviewMap.ContainsKey(e.Original)) e.Status = "已校对";
                            e.Translation = t;
                        }
                        string rv;
                        e.ReviewNote = reviewMap.TryGetValue(e.Original, out rv) ? rv : "";
                    }
                    if(!isUnity) SaveDict();
                    ApplyCurrentFilter();
                    UpdateReviewBadge();
                    RecordCurrentProject();
                    int okCnt = run != null ? run.SessionOk : 0;
                    int failCnt = run != null ? run.SessionFail : 0;
                    EndLiveTask(1.0, (wasCancelled ? "AI 校对已停止：" : "AI 校对完成：") + "精修 " + okCnt + " 条 · 剩余复核 " + reviewMap.Count + " 条", wasCancelled);
                    SetStats(wasCancelled ? "校对已停止" : "AI 校对完成", "成功精修 " + okCnt + " 条", "剩余复核 " + reviewMap.Count + " 条");
                    AddLog((wasCancelled ? "AI 校对已暂停：" : "一键 AI 校对完成：") + "成功精修 " + okCnt + " 条，保留原译 " + failCnt + " 条；词典已自动更新（游戏中按 Alt+R 即可热重载生效）。");
                    if(run != null && !string.IsNullOrWhiteSpace(run.LastError)) AddLog("校对接口提示：" + run.LastError);
                });
            }
            catch { translationRunning = false; cancelRequested = false; }
        });
    }
    void RunAiRetranslate()
    {
        if(translationRunning || scanRunning){ AddLog("当前有后台任务正在运行，请稍候或先点「停止任务」。"); return; }
        if(!Directory.Exists(Root) || allEntries.Count == 0){ MessageBox.Show(this, "请先拖入游戏并完成扫描。"); return; }
        if(!translatorCfg.HasOpenAiEndpoint && !translatorCfg.HasLocalEndpoint && !translatorCfg.UseLocalOnly)
        {
            MessageBox.Show(this, "AI 重新翻译需要至少配置一个云端或本地大模型，即将为你打开「翻译引擎设置」。", "需要配置大模型", MessageBoxButtons.OK, MessageBoxIcon.Information);
            OpenTranslatorSettings();
            if(!translatorCfg.HasOpenAiEndpoint && !translatorCfg.HasLocalEndpoint && !translatorCfg.UseLocalOnly) return;
        }

        string root = Root;
        bool isUnity = Unity10.Is(root);
        var legacy = AiRetranslate.LegacyGoogleKeys(root, isUnity);
        int legacyInProject = allEntries.Count(e => legacy.Contains(e.Original) && !string.IsNullOrWhiteSpace(e.Translation));
        int allDone = allEntries.Count(e => !string.IsNullOrWhiteSpace(e.Translation));
        int filteredDone = entries.Count(e => !string.IsNullOrWhiteSpace(e.Translation));

        int scope = 1;
        using(var dlg = new Form())
        {
            dlg.Text = "AI 重新翻译";
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false; dlg.MinimizeBox = false;
            dlg.ClientSize = new Size(S(470), S(236));
            dlg.Font = new Font("Microsoft YaHei UI", 9F);
            var lbl = new Label { Text = "选择要交给 AI 重新翻译的范围（现有译文会被覆盖）：", Left = S(16), Top = S(14), Width = S(438), Height = S(22) };
            var r1 = new RadioButton { Text = "仅老版机翻条目（推荐）· " + legacyInProject + " 条", Left = S(16), Top = S(44), Width = S(438), Height = S(24), Checked = true };
            var r2 = new RadioButton { Text = "当前项目全部已译条目 · " + allDone + " 条", Left = S(16), Top = S(72), Width = S(438), Height = S(24) };
            var r3 = new RadioButton { Text = "当前筛选结果里的已译条目 · " + filteredDone + " 条", Left = S(16), Top = S(100), Width = S(438), Height = S(24) };
            var note = new Label { Text = "• 走与「一键汉化」相同的管线：术语表强制套用、云端 400 自动二分、敏感句交本地模型\r\n• 翻完自动写回词典与断点日志，并同步更新本地资料库同名条目\r\n• 没翻成功的条目保留原译文，不会出现空白", Left = S(16), Top = S(132), Width = S(438), Height = S(62), ForeColor = UiPalette.TextSecondary };
            var ok = new Button { Text = "开始重译", DialogResult = DialogResult.OK, Left = S(256), Top = S(200), Width = S(92), Height = S(28) };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Left = S(360), Top = S(200), Width = S(92), Height = S(28) };
            dlg.Controls.AddRange(new Control[] { lbl, r1, r2, r3, note, ok, cancel });
            dlg.AcceptButton = ok; dlg.CancelButton = cancel;
            if(dlg.ShowDialog(this) != DialogResult.OK) return;
            scope = r1.Checked ? 1 : (r2.Checked ? 2 : 3);
        }

        List<TextEntry> targets;
        if(scope == 1) targets = allEntries.Where(e => legacy.Contains(e.Original) && !string.IsNullOrWhiteSpace(e.Translation)).ToList();
        else if(scope == 2) targets = allEntries.Where(e => !string.IsNullOrWhiteSpace(e.Translation)).ToList();
        else targets = entries.Where(e => !string.IsNullOrWhiteSpace(e.Translation)).ToList();

        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var forceKeys = new List<string>();
        foreach(var e in targets) if(!string.IsNullOrWhiteSpace(e.Original) && seenKeys.Add(e.Original)) forceKeys.Add(e.Original);
        if(forceKeys.Count == 0){ MessageBox.Show(this, "所选范围内没有可重译的条目。"); return; }

        string modelTag = translatorCfg.UseLocalOnly ? translatorCfg.LocalModel : (translatorCfg.OpenAiModel + (translatorCfg.HasLocalEndpoint ? ("+" + translatorCfg.LocalModel) : ""));
        if(MessageBox.Show(this, "将把 " + forceKeys.Count + " 条已译条目交给 AI（" + modelTag + "）重新翻译。\n\n现有译文会被覆盖；没翻成功的条目保留原译文。\n\n是否立即开始？", "AI 重新翻译", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        var mapSnap = new Dictionary<string, string>(dict, StringComparer.Ordinal);
        var revSnap = new Dictionary<string, string>(reviewMap, StringComparer.Ordinal);
        var cfgSnap = translatorCfg;
        var before = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach(var k in forceKeys){ string v; if(mapSnap.TryGetValue(k, out v)) before[k] = v; }

        cancelRequested = false;
        translationRunning = true;
        UpdateStopButton();
        BeginLiveTask("AI 重新翻译 (" + modelTag + ")", 0.0, "0 / " + forceKeys.Count + "（正在请求模型...）");
        AddLog("开始 AI 重新翻译：共 " + forceKeys.Count + " 条（模型：" + modelTag + "）。");

        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            DateTime lastUi = DateTime.MinValue;
            int restored = 0;
            BatchRunProgress run = null;
            try
            {
                run = AiRetranslate.Run(root, isUnity, allEntries, mapSnap, revSnap, cfgSnap, forceKeys, () => cancelRequested,
                    delegate(BatchRunProgress p)
                    {
                        if((DateTime.UtcNow - lastUi).TotalMilliseconds < 300 && !p.Cancelled) return;
                        lastUi = DateTime.UtcNow;
                        int pct = p.TotalUnique > 0 ? (int)(p.SessionDone * 100L / p.TotalUnique) : 100;
                        try
                        {
                            BeginInvoke((Action)delegate
                            {
                                double r = p.TotalUnique > 0 ? (double)p.SessionDone / p.TotalUnique : 1.0;
                                UpdateLiveTask(r, p.SessionDone + " / " + p.TotalUnique + " (" + pct + "%) · 重译成功 " + p.SessionOk + " · [" + (p.CurrentScene ?? "") + "]");
                                if(!showingRecentView)
                                    SetStats("AI 重新翻译 (" + pct + "%)", "已重译 " + p.SessionOk + "/" + p.TotalUnique, "失败 " + p.SessionFail);
                                state.Text = "正在 AI 重新翻译 [" + (p.CurrentScene ?? "") + "]：" + p.SessionDone + "/" + p.TotalUnique;
                            });
                        }
                        catch { }
                    }, out restored);
            }
            catch(Exception ex){ AddLog("AI 重新翻译异常：" + ex.Message); }

            int libPatched = 0;
            try
            {
                var changed = new List<KeyValuePair<string, string>>();
                foreach(var kv in mapSnap)
                {
                    string old;
                    if(before.TryGetValue(kv.Key, out old) && !string.Equals(old, kv.Value, StringComparison.Ordinal)) changed.Add(kv);
                }
                libPatched = AiRetranslate.PatchGlobalLibrary(changed);
            }
            catch { }
            try { ExportLunaRengongJson(root, mapSnap); } catch { }

            try
            {
                BeginInvoke((Action)delegate
                {
                    translationRunning = false;
                    bool wasCancelled = cancelRequested || (run != null && run.Cancelled);
                    cancelRequested = false;
                    UpdateStopButton();
                    if(Root != root) return;
                    foreach(var kv in mapSnap) dict[kv.Key] = kv.Value;
                    reviewMap = revSnap;
                    foreach(var e in allEntries)
                    {
                        string t;
                        if(dict.TryGetValue(e.Original, out t) && !string.IsNullOrWhiteSpace(t)) e.Translation = t;
                        string rv;
                        e.ReviewNote = reviewMap.TryGetValue(e.Original, out rv) ? rv : "";
                    }
                    if(!isUnity) SaveDict();
                    ApplyCurrentFilter();
                    UpdateReviewBadge();
                    RecordCurrentProject();
                    int okCnt = run != null ? run.SessionOk : 0;
                    int failCnt = run != null ? run.SessionFail : 0;
                    EndLiveTask(1.0, (wasCancelled ? "AI 重译已停止：" : "AI 重译完成：") + "成功 " + okCnt + " 条 · 保留原译 " + (failCnt + restored) + " 条", wasCancelled);
                    SetStats(wasCancelled ? "AI 重译已停止" : "AI 重译完成", "成功重译 " + okCnt + " 条", "保留原译 " + (failCnt + restored) + " 条");
                    AddLog((wasCancelled ? "AI 重新翻译已暂停：" : "AI 重新翻译完成：") + "成功 " + okCnt + " 条，保留原译 " + (failCnt + restored) + " 条；已同步本地资料库 " + libPatched + " 条，游戏中按 Alt+R 热重载生效。");
                    if(run != null && !string.IsNullOrWhiteSpace(run.LastError)) AddLog("重译接口提示：" + run.LastError);
                });
            }
            catch { translationRunning = false; cancelRequested = false; }
        });
    }
    void OpenOrCreateGlossary()
    {
        if(!Directory.Exists(Root)){ MessageBox.Show(this,"请先选择游戏目录，术语表将保存在该游戏根目录（Hanhua10-Glossary.tsv）。"); return; }
        string path = GlossaryStore.EnsureTemplate(Root);
        var current = GlossaryStore.Load(Root);

        using(var dlg = new Form())
        {
            dlg.Text = "图形化术语表管理（支持一键全篇统一替换）";
            dlg.Size = new Size(S(640), S(520));
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false; dlg.MinimizeBox = false;
            dlg.BackColor = UiPalette.WindowBg;
            dlg.Font = new Font("Microsoft YaHei UI", 9F);

            var tip = new Label
            {
                Text = "填写「原文或旧错译名 → 标准译名」：不仅用于后续 AI 翻译，点「应用到已有译文」可立刻统一全篇人名/技能/术语。",
                Left = S(16), Top = S(12), Width = S(595), Height = S(36),
                ForeColor = UiPalette.TextSecondary
            };
            var gv = new DataGridView
            {
                Left = S(16), Top = S(52), Width = S(592), Height = S(356),
                BackgroundColor = UiPalette.Surface,
                BorderStyle = BorderStyle.FixedSingle,
                RowHeadersVisible = false,
                AllowUserToAddRows = true,
                AllowUserToDeleteRows = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeight = S(30)
            };
            gv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "原文 / 需替换的旧译名", FillWeight = 50 });
            gv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "标准译名", FillWeight = 50 });
            foreach(var kv in current) gv.Rows.Add(kv.Key, kv.Value);

            Func<Dictionary<string, string>> collectMap = delegate
            {
                gv.EndEdit();
                var m = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach(DataGridViewRow r in gv.Rows)
                {
                    if(r.IsNewRow) continue;
                    string k = (r.Cells[0].Value ?? "").ToString().Trim();
                    string v = (r.Cells[1].Value ?? "").ToString().Trim();
                    if(k.Length > 0 && v.Length > 0) m[k] = v;
                }
                return m;
            };

            var btnSave = MakeBtn("仅保存术语表", ModernButtonTone.Default, delegate
            {
                var m = collectMap();
                GlossaryStore.Save(Root, m);
                AddLog("术语表已保存（共 " + m.Count + " 条）：" + path);
                MessageBox.Show(dlg, "已保存 " + m.Count + " 条术语。", "术语表已保存", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            btnSave.SetBounds(S(16), S(422), S(128), S(36));

            var btnApply = MakeBtn("保存并应用到全部已有译文", ModernButtonTone.Primary, delegate
            {
                if(translationRunning){ MessageBox.Show(dlg, "当前正在翻译中，请先停止任务再批量替换。"); return; }
                var m = collectMap();
                GlossaryStore.Save(Root, m);
                List<Tuple<string, string, string>> changed;
                int cnt = GlossaryStore.ApplyToTranslations(dict, m, out changed);
                if(cnt > 0)
                {
                    bool isUnity = Unity10.Is(Root);
                    ResumeJournal.AppendBatch(Root, isUnity, changed, "glossary");
                    if(isUnity) Nani.Save(Root, dict);
                    else SaveDict();
                    ApplyDictToEntries();
                    ApplyCurrentFilter();
                    RecordCurrentProject();
                }
                AddLog("术语表已保存（" + m.Count + " 条）并全篇统一替换了 " + cnt + " 条已有译文" + (cnt > 0 ? "，已自动写回词典与断点日志。" : "。"));
                MessageBox.Show(dlg, "术语表已保存（" + m.Count + " 条）。\r\n全篇统一替换了 " + cnt + " 条已有译文" + (cnt > 0 ? "，并已自动写回游戏词典！" : "（当前已有译文均已符合标准）。"), "应用完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            btnApply.SetBounds(S(154), S(422), S(204), S(36));

            var btnNotepad = MakeBtn("记事本打开", ModernButtonTone.Subtle, delegate
            {
                try { Process.Start("notepad.exe", "\"" + path + "\""); } catch { }
            });
            btnNotepad.SetBounds(S(368), S(422), S(106), S(36));

            var btnClose = MakeBtn("关闭", ModernButtonTone.Subtle, delegate { dlg.Close(); });
            btnClose.SetBounds(S(522), S(422), S(86), S(36));

            dlg.Controls.AddRange(new Control[] { tip, gv, btnSave, btnApply, btnNotepad, btnClose });
            dlg.ShowDialog(this);
        }
    }

    void ExportPatchZip()
    {
        if(!Directory.Exists(Root)){ MessageBox.Show(this, "请先选择要打包补丁的游戏目录。"); return; }
        if(translationRunning){ MessageBox.Show(this, "当前正在翻译中，请先等待完成或停止任务。"); return; }
        bool isUnity = Unity10.Is(Root);
        if(isUnity && dict.Count > 0) { try { Nani.Save(Root, dict); } catch { } }
        string gameName = Path.GetFileName(Root.TrimEnd('\\', '/'));
        using(var sfd = new SaveFileDialog())
        {
            sfd.Title = "导出独立汉化补丁包（仅含补丁与词典，不含游戏本体）";
            sfd.Filter = "ZIP 补丁包 (*.zip)|*.zip";
            sfd.FileName = gameName + "_汉化补丁.zip";
            if(sfd.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                string outZip = sfd.FileName;
                if(File.Exists(outZip)) File.Delete(outZip);
                int packed = 0;
                using(var zip = System.IO.Compression.ZipFile.Open(outZip, System.IO.Compression.ZipArchiveMode.Create))
                {
                    Action<string> addFileIfExists = rel =>
                    {
                        string full = Path.Combine(Root, rel);
                        if(File.Exists(full))
                        {
                            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, full, rel.Replace('\\', '/'), System.IO.Compression.CompressionLevel.Optimal);
                            packed++;
                        }
                    };
                    Action<string> addDirIfExists = relDir =>
                    {
                        string fullDir = Path.Combine(Root, relDir);
                        if(!Directory.Exists(fullDir)) return;
                        foreach(string f in Directory.GetFiles(fullDir, "*", SearchOption.AllDirectories))
                        {
                            string fn = Path.GetFileName(f);
                            if(fn.Equals("HanhuaCache.txt", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || fn.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                            string entryName = f.Substring(Root.TrimEnd('\\', '/').Length + 1).Replace('\\', '/');
                            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, f, entryName, System.IO.Compression.CompressionLevel.Optimal);
                            packed++;
                        }
                    };

                    if(isUnity)
                    {
                        addFileIfExists("winhttp.dll");
                        addFileIfExists("doorstop_config.ini");
                        addDirIfExists(@"BepInEx\core");
                        addDirIfExists(@"BepInEx\config");
                        addDirIfExists(@"BepInEx\plugins");
                        addDirIfExists(@"BepInEx\Translation");
                    }
                    addFileIfExists("Hanhua10-Glossary.tsv");
                    addFileIfExists("Hanhua10-Luna.json");
                    addFileIfExists("hanhua_dict.txt");
                }
                double mb = new FileInfo(outZip).Length / (1024.0 * 1024.0);
                AddLog("独立汉化补丁包已导出：" + outZip + "（共 " + packed + " 个文件，" + mb.ToString("0.00") + " MB）。");
                MessageBox.Show(this, "独立汉化补丁包已导出：\r\n" + outZip + "\r\n共包含 " + packed + " 个文件（" + mb.ToString("0.00") + " MB），可直接解压到游戏根目录使用！", "打包成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch(Exception ex)
            {
                AddLog("打包汉化补丁失败：" + ex.Message);
                MessageBox.Show(this, "打包失败：" + ex.Message);
            }
        }
    }

    void LaunchLunaBridge()
    {
        string lunaJson = "";
        if(Directory.Exists(Root) && dict.Count > 0)
        {
            try { ExportLunaRengongJson(Root, dict); lunaJson = Path.Combine(Root, "Hanhua10-Luna.json"); } catch { }
        }
        string toolsRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools");
        string lunaExe = null;
        if(Directory.Exists(toolsRoot))
            lunaExe = Directory.GetFiles(toolsRoot, "LunaTranslator.exe", SearchOption.AllDirectories).FirstOrDefault();
        if(lunaExe == null)
        {
            using(var ofd = new OpenFileDialog())
            {
                ofd.Title = "选择本机已下载的 LunaTranslator.exe（可选，取消则仅导出译文 JSON）";
                ofd.Filter = "LunaTranslator.exe|LunaTranslator.exe|可执行文件 (*.exe)|*.exe";
                if(ofd.ShowDialog(this) == DialogResult.OK) lunaExe = ofd.FileName;
            }
        }
        if(!string.IsNullOrEmpty(lunaJson))
        {
            try { Clipboard.SetText(lunaJson); } catch { }
            AddLog("已导出 LunaTranslator 本地译文库（路径已复制到剪贴板）：" + lunaJson);
        }
        if(lunaExe != null && File.Exists(lunaExe))
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = lunaExe, WorkingDirectory = Path.GetDirectoryName(lunaExe), UseShellExecute = true });
                AddLog("已启动 LunaTranslator：" + lunaExe);
                if(!string.IsNullOrEmpty(lunaJson))
                    MessageBox.Show(this, "已启动 LunaTranslator，并已导出本游戏的本地译文库：\r\n" + lunaJson + "\r\n\r\n（路径已自动复制到剪贴板，在 LunaTranslator 的「翻译设置 → 人工翻译 → JSON 路径」粘贴即可实现免联网秒出中文！）", "LunaTranslator 联动", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch(Exception ex) { MessageBox.Show(this, "启动 LunaTranslator 失败：" + ex.Message); }
        }
        else
        {
            MessageBox.Show(this, "未找到 LunaTranslator.exe（预期位置：" + toolsRoot + "）。" + (!string.IsNullOrEmpty(lunaJson) ? ("\r\n\r\n本游戏的 Luna 译文库已生成：\r\n" + lunaJson) : ""), "未找到 LunaTranslator", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
    void OpenTranslatorSettings()
    {
        using(var dlg = new Form())
        {
            dlg.Text = "双 API 翻译引擎设置（云端极速 + 本地无审查）";
            dlg.Size = new Size(S(610), S(605));
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
            dlg.MaximizeBox = false; dlg.MinimizeBox = false;
            dlg.BackColor = UiPalette.WindowBg; dlg.ForeColor = UiPalette.TextPrimary;
            dlg.Font = new Font("Microsoft YaHei UI", 9F);

            var rbGoogle = new RadioButton { Text = "1. Google 免费通道（0 元，免配置）", Left = S(20), Top = S(14), Width = S(550), Height = S(23), Checked = !translatorCfg.UseOpenAi && !translatorCfg.UseHybrid && !translatorCfg.UseLocalOnly, ForeColor = UiPalette.TextPrimary };
            var rbHybrid = new RadioButton { Text = "2. 智能省钱双引擎（推荐：云端翻长剧情 + Google翻短词 + 本地Sakura接管400）", Left = S(20), Top = S(40), Width = S(565), Height = S(23), Checked = translatorCfg.UseHybrid, ForeColor = UiPalette.SuccessText, Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold) };
            var rbOpenAi = new RadioButton { Text = "3. 双 API 全精翻（云端主翻 + 本地 Sakura 接管 400 敏感句）", Left = S(20), Top = S(66), Width = S(550), Height = S(23), Checked = translatorCfg.UseOpenAi, ForeColor = UiPalette.Accent };
            var rbLocal = new RadioButton { Text = "4. 纯本地 Sakura 8B 离线精翻（0 元、无审查、全走本机显卡）", Left = S(20), Top = S(92), Width = S(550), Height = S(23), Checked = translatorCfg.UseLocalOnly, ForeColor = Color.FromArgb(124, 58, 237) };

            var lblSec1 = new Label { Text = "【API 1 · 云端主引擎（阿里云百炼 / DeepSeek）】", Left = S(20), Top = S(124), Width = S(500), Height = S(20), Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold), ForeColor = UiPalette.Accent };
            var lblUrl = new Label { Text = "云端 API 地址:", Left = S(20), Top = S(152), Width = S(120), Height = S(24) };
            var urlIn = new RoundedInput { Left = S(145), Top = S(148), Width = S(425), Height = S(29) }; urlIn.Inner.Text = translatorCfg.OpenAiBaseUrl ?? "";
            var lblKey = new Label { Text = "云端 API Key:", Left = S(20), Top = S(186), Width = S(120), Height = S(24) };
            var keyIn = new RoundedInput { Left = S(145), Top = S(182), Width = S(425), Height = S(29) }; keyIn.Inner.Text = translatorCfg.OpenAiApiKey ?? ""; keyIn.Inner.UseSystemPasswordChar = true;
            var lblModel = new Label { Text = "云端模型名:", Left = S(20), Top = S(220), Width = S(120), Height = S(24) };
            var modelIn = new RoundedInput { Left = S(145), Top = S(216), Width = S(425), Height = S(29) }; modelIn.Inner.Text = translatorCfg.OpenAiModel ?? "";

            var lblBatch = new Label { Text = "云端每批条数:", Left = S(20), Top = S(256), Width = S(105), Height = S(24) };
            var numBatch = new NumericUpDown { Left = S(130), Top = S(252), Width = S(75), Minimum = 4, Maximum = 80, Value = Math.Max(4, Math.Min(80, translatorCfg.BatchMaxItems)) };
            var lblConc = new Label { Text = "云端并发:", Left = S(225), Top = S(256), Width = S(72), Height = S(24) };
            var numConc = new NumericUpDown { Left = S(300), Top = S(252), Width = S(70), Minimum = 1, Maximum = 12, Value = Math.Max(1, Math.Min(12, translatorCfg.MaxConcurrency)) };
            var lblDelay = new Label { Text = "间隔(ms):", Left = S(395), Top = S(256), Width = S(70), Height = S(24) };
            var numDelay = new NumericUpDown { Left = S(470), Top = S(252), Width = S(100), Minimum = 0, Maximum = 5000, Increment = 50, Value = Math.Max(0, Math.Min(5000, translatorCfg.RequestDelayMs)) };

            var lblSec2 = new Label { Text = "【API 2 · 本地无审查引擎（Ollama / Sakura 8B，自动接管云端 400 敏感句）】", Left = S(20), Top = S(296), Width = S(550), Height = S(20), Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Bold), ForeColor = UiPalette.SuccessText };
            var chkLocalFallback = new CheckBox { Text = "启用本地 API 接管 400 审核拦截", Left = S(20), Top = S(320), Width = S(270), Height = S(23), Checked = translatorCfg.EnableLocalFallback, ForeColor = UiPalette.TextPrimary };
            var chkNoThink = new CheckBox { Text = "关闭思考过程（提速 3~5 倍）", Left = S(310), Top = S(320), Width = S(255), Height = S(23), Checked = translatorCfg.DisableLocalThinking, ForeColor = UiPalette.WarningText };
            var lblLocUrl = new Label { Text = "本地 API 地址:", Left = S(20), Top = S(350), Width = S(120), Height = S(24) };
            var locUrlIn = new RoundedInput { Left = S(145), Top = S(346), Width = S(425), Height = S(29) }; locUrlIn.Inner.Text = translatorCfg.LocalBaseUrl ?? "http://127.0.0.1:11434/v1";
            var lblLocModel = new Label { Text = "本地模型名:", Left = S(20), Top = S(384), Width = S(120), Height = S(24) };
            var locModelIn = new RoundedInput { Left = S(145), Top = S(380), Width = S(425), Height = S(29) }; locModelIn.Inner.Text = translatorCfg.LocalModel ?? "sakura-8b";

            var lblLocBatch = new Label { Text = "本地每批条数:", Left = S(20), Top = S(420), Width = S(105), Height = S(24) };
            var numLocBatch = new NumericUpDown { Left = S(130), Top = S(416), Width = S(75), Minimum = 2, Maximum = 40, Value = Math.Max(2, Math.Min(40, translatorCfg.LocalBatchMaxItems)) };
            var lblLocConc = new Label { Text = "本地并发:", Left = S(225), Top = S(420), Width = S(72), Height = S(24) };
            var numLocConc = new NumericUpDown { Left = S(300), Top = S(416), Width = S(70), Minimum = 1, Maximum = 4, Value = Math.Max(1, Math.Min(4, translatorCfg.LocalMaxConcurrency)) };
            var lblLocDelay = new Label { Text = "间隔(ms):", Left = S(395), Top = S(420), Width = S(70), Height = S(24) };
            var numLocDelay = new NumericUpDown { Left = S(470), Top = S(416), Width = S(100), Minimum = 0, Maximum = 5000, Increment = 50, Value = Math.Max(0, Math.Min(5000, translatorCfg.LocalRequestDelayMs)) };

            var chkGlossary = new CheckBox { Text = "自动加载项目术语表 (Hanhua10-Glossary.tsv)", Left = S(20), Top = S(456), Width = S(520), Height = S(24), Checked = translatorCfg.AutoUseGlossary, ForeColor = UiPalette.TextPrimary };
            var lblNote = new Label { Text = "提示：云端建议每批 30 条 / 并发 8 / 间隔 0ms；本地 RTX 2070 异步并行兜底建议 10 条 / 并发 1。", Left = S(20), Top = S(484), Width = S(555), Height = S(20), ForeColor = UiPalette.TextSecondary };

            var btnPresetDual = CreateStyledButton("双API预设", S(20), S(514), S(96), S(34), delegate
            {
                rbOpenAi.Checked = true;
                urlIn.Inner.Text = "https://dashscope.aliyuncs.com/compatible-mode/v1";
                if(string.IsNullOrWhiteSpace(modelIn.Inner.Text) || modelIn.Inner.Text == "sakura-8b") modelIn.Inner.Text = "qwen-plus";
                chkLocalFallback.Checked = true;
                chkNoThink.Checked = true;
                locUrlIn.Inner.Text = "http://127.0.0.1:11434/v1";
                locModelIn.Inner.Text = "sakura-8b";
                numBatch.Value = 30; numConc.Value = 8; numDelay.Value = 0;
                numLocBatch.Value = 10; numLocConc.Value = 1; numLocDelay.Value = 0;
            }, false);
            var btnPresetLocal = CreateStyledButton("纯本地预设", S(124), S(514), S(98), S(34), delegate
            {
                rbLocal.Checked = true;
                chkLocalFallback.Checked = true;
                chkNoThink.Checked = true;
                locUrlIn.Inner.Text = "http://127.0.0.1:11434/v1";
                locModelIn.Inner.Text = "sakura-8b";
                numLocBatch.Value = 10; numLocConc.Value = 1; numLocDelay.Value = 0;
            }, false);
            var btnTestApi = CreateStyledButton("测试连接", S(230), S(514), S(96), S(34), delegate
            {
                var testCfg = new TranslatorConfig
                {
                    Mode = rbLocal.Checked ? "local" : (rbHybrid.Checked ? "hybrid" : (rbOpenAi.Checked ? "openai" : "google")),
                    OpenAiBaseUrl = urlIn.Inner.Text.Trim(),
                    OpenAiApiKey = keyIn.Inner.Text.Trim(),
                    OpenAiModel = modelIn.Inner.Text.Trim(),
                    EnableLocalFallback = chkLocalFallback.Checked,
                    DisableLocalThinking = chkNoThink.Checked,
                    LocalBaseUrl = locUrlIn.Inner.Text.Trim(),
                    LocalModel = locModelIn.Inner.Text.Trim()
                };
                dlg.Cursor = Cursors.WaitCursor;
                try
                {
                    string ch;
                    string sample = Translator10.TranslateSingleLineLive("おはよう、今日もいい天気だね。", testCfg, null, out ch);
                    MessageBox.Show(dlg, !string.IsNullOrWhiteSpace(sample)
                        ? ("连接成功！\r\n通道：" + ch + "\r\n测试译文：" + sample)
                        : "接口返回为空，请检查地址、Key 和模型名。", "API 连接测试", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch(Exception ex)
                {
                    MessageBox.Show(dlg, "连接失败：\r\n" + ex.Message, "API 连接测试", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { dlg.Cursor = Cursors.Default; }
            }, false);

            var btnOk = CreateStyledButton("保存设置", S(380), S(514), S(94), S(34), delegate
            {
                translatorCfg.Mode = rbLocal.Checked ? "local" : (rbHybrid.Checked ? "hybrid" : (rbOpenAi.Checked ? "openai" : "google"));
                translatorCfg.OpenAiBaseUrl = urlIn.Inner.Text.Trim();
                translatorCfg.OpenAiApiKey = keyIn.Inner.Text.Trim();
                translatorCfg.OpenAiModel = modelIn.Inner.Text.Trim();
                translatorCfg.EnableLocalFallback = chkLocalFallback.Checked;
                translatorCfg.DisableLocalThinking = chkNoThink.Checked;
                translatorCfg.LocalBaseUrl = locUrlIn.Inner.Text.Trim();
                translatorCfg.LocalModel = locModelIn.Inner.Text.Trim();
                translatorCfg.BatchMaxItems = (int)numBatch.Value;
                translatorCfg.MaxConcurrency = (int)numConc.Value;
                translatorCfg.RequestDelayMs = (int)numDelay.Value;
                translatorCfg.LocalBatchMaxItems = (int)numLocBatch.Value;
                translatorCfg.LocalMaxConcurrency = (int)numLocConc.Value;
                translatorCfg.LocalRequestDelayMs = (int)numLocDelay.Value;
                translatorCfg.AutoUseGlossary = chkGlossary.Checked;
                translatorCfg.Save();
                UpdateEngineBadge();
                AddLog("翻译引擎已更新：" + enginePill.Text + " | 云端(" + translatorCfg.BatchMaxItems + "条/" + translatorCfg.MaxConcurrency + "并发) · 本地(" + translatorCfg.LocalBatchMaxItems + "条/" + translatorCfg.LocalMaxConcurrency + "并发)");
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }, true);
            var btnCancel = CreateStyledButton("取消", S(482), S(514), S(88), S(34), delegate { dlg.Close(); }, false);

            dlg.Controls.AddRange(new Control[] { rbGoogle, rbHybrid, rbOpenAi, rbLocal, lblSec1, lblUrl, urlIn, lblKey, keyIn, lblModel, modelIn, lblBatch, numBatch, lblConc, numConc, lblDelay, numDelay, lblSec2, chkLocalFallback, chkNoThink, lblLocUrl, locUrlIn, lblLocModel, locModelIn, lblLocBatch, numLocBatch, lblLocConc, numLocConc, lblLocDelay, numLocDelay, chkGlossary, lblNote, btnPresetDual, btnPresetLocal, btnTestApi, btnOk, btnCancel });
            dlg.ShowDialog(this);
        }
    }
    void RunUnityDiagnostics()
    {
        if(!Directory.Exists(Root)){ MessageBox.Show(this, "请先选择游戏目录。"); return; }
        var report = Unity10.Diagnose(Root);
        string text = report.FormatText();
        liveBox.Text = text;
        AddLog("后台诊断完成：发现 " + report.Issues.Count + " 项注意点（详见右侧面板）。");
        if(report.IsUnity && report.IsMonoX64 && (report.TmpHookFailureCount > 0 || !report.TmpFallbackFontReady || !report.HideManagerReady))
        {
            var ask = MessageBox.Show(this, text + "\r\n\r\n是否立即自动修复 BepInEx / XUnity 配置" + (report.TmpHookFailureCount > 0 ? "（并开启 ForceMonoModHooks=True 尝试解决 TMP 钩子失败）" : "") + "？", "Unity / XUnity 后台诊断", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if(ask == DialogResult.Yes)
            {
                try
                {
                    string msg = Unity10.Change(Root, false, new Dictionary<string, string>(), report.TmpHookFailureCount > 0);
                    AddLog("自动修复完成：" + msg);
                }
                catch(Exception ex) { AddLog("自动修复失败：" + ex.Message); MessageBox.Show(this, ex.Message); }
            }
        }
        else
        {
            MessageBox.Show(this, text, "Unity / XUnity 后台诊断", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
    void SaveAndShowLocalLibrary()
    {
        SetActiveNav(navLibrary);
        scanGeneration++; scanRunning=false; pendingScanAction=null;
        foreach(var e in allEntries) if(!string.IsNullOrWhiteSpace(e.Original)&&!string.IsNullOrWhiteSpace(e.Translation)) dict[e.Original]=e.Translation;
        try
        {
            if(dict.Count>0) SaveDict();
            string path=GlobalDictPath();
            var library=new Dictionary<string,string>();
            if(File.Exists(path))
            {
                var ser=new JavaScriptSerializer(); ser.MaxJsonLength=int.MaxValue;
                var raw=ser.DeserializeObject(File.ReadAllText(path,Encoding.UTF8)) as Dictionary<string,object>;
                if(raw!=null) foreach(var kv in raw) if(kv.Value!=null) library[kv.Key]=kv.Value.ToString();
            }
            entries.RaiseListChangedEvents=false;
            entries.Clear();
            foreach(var kv in library.Take(PreviewLimit)) entries.Add(new TextEntry{Status="资料库",File="本地缓存",Path="global",Original=kv.Key,Translation=kv.Value,Kind="library"});
            entries.RaiseListChangedEvents=true; entries.ResetBindings();
            SetStats("本地资料库",library.Count+" 条译文",library.Count>PreviewLimit?"显示前 "+PreviewLimit+" 条":"已全部显示");
            AddLog("已保存并打开本地资料库："+library.Count+" 条。 ");
            state.Text="资料库位置："+path;
        }
        catch(Exception ex){ AddLog("打开本地资料库失败："+ex.Message); }
    }

    void WireDrop(Control c)
    {
        c.AllowDrop=true;
        c.DragEnter+=delegate(object sender, DragEventArgs e){ if(e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect=DragDropEffects.Copy; };
        c.DragDrop+=delegate(object sender, DragEventArgs e){ var files=e.Data.GetData(DataFormats.FileDrop) as string[]; if(files!=null && files.Length>0) HandleDroppedPaths(files); };
    }
    void WireDropTree(Control c){ WireDrop(c); foreach(Control child in c.Controls) WireDropTree(child); }
    bool IsTranslationFile(string path)
    {
        if(!File.Exists(path)) return false;
        string ext=Path.GetExtension(path).ToLowerInvariant();
        return ext==".json"||ext==".tsv"||ext==".csv"||ext==".txt";
    }
    void HandleDroppedPaths(string[] paths)
    {
        if(translationRunning){AddLog("翻译中，请等待本轮结束。");return;}
        var project=paths.FirstOrDefault(p=>Directory.Exists(p)||(File.Exists(p)&&Path.GetExtension(p).Equals(".exe",StringComparison.OrdinalIgnoreCase)));
        if(project!=null) { SetProjectPath(project,true); return; }

        // Check if user dropped a raw novel / subtitle / markdown file (.txt, .md, .srt, .ass)
        var rawDoc = paths.FirstOrDefault(p => DocTranslator.IsRawDocumentFile(p));
        if(rawDoc != null) { SetSingleDocumentPath(rawDoc, true); return; }

        var translations=paths.Where(IsTranslationFile).ToArray();
        if(translations.Length>0) ImportTranslationFiles(translations,true);
        else AddLog("未识别拖入内容：请拖入游戏 EXE/目录、生肉文本(.txt/.md/.srt/.ass)或译文词典。");
    }
    void SetSingleDocumentPath(string filePath, bool scan)
    {
        if(translationRunning){ AddLog("预翻译中，请勿切换文件。"); return; }
        if(!File.Exists(filePath)){ MessageBox.Show(this, "文件不存在：" + filePath); return; }
        showingRecentView = false;
        UpdateGridActionButtons();
        SetActiveNav(navWorkspace);
        selectedExe = "";
        manualEditedKeys.Clear();
        selectedDocFile = Path.GetFullPath(filePath);
        folderBox.Text = Path.GetDirectoryName(selectedDocFile);
        scanGeneration++; scanRunning = false; pendingScanAction = null;
        scannedRoot = "";
        allEntries.Clear(); entries.Clear();
        AddLog("已进入生肉文本/字幕模式：" + Path.GetFileName(selectedDocFile) + "（写回将生成 _中文 副本，绝不覆盖原文件）");
        if(scan) ScanProject();
    }
    void SetProjectPath(string path,bool scan)
    {
        if(translationRunning){AddLog("预翻译中，请勿切换游戏。");return;}
        if(string.IsNullOrWhiteSpace(path)) return;
        path=path.Trim('"');
        if(File.Exists(path) && DocTranslator.IsRawDocumentFile(path)) { SetSingleDocumentPath(path, scan); return; }
        showingRecentView = false;
        UpdateGridActionButtons();
        SetActiveNav(navWorkspace);
        selectedExe="";
        manualEditedKeys.Clear();
        selectedDocFile="";
        if(File.Exists(path))
        {
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".exe") { selectedExe=path; AddLog("已接收 EXE："+Path.GetFileName(path)); }
            path=Path.GetDirectoryName(path);
        }
        if(!Directory.Exists(path)){ MessageBox.Show(this,"路径不存在："+path); return; }
        string candidate=path;
        for(int depth=0;depth<4 && !Unity10.Is(candidate);depth++){
            var children=Directory.GetDirectories(candidate);
            if(children.Length!=1 || (File.GetAttributes(children[0]) & FileAttributes.ReparsePoint)!=0)break;
            candidate=children[0];
        }
        if(Unity10.Is(candidate))path=candidate;
        folderBox.Text=path;
        scanGeneration++; scanRunning=false; pendingScanAction=null;
        scannedRoot="";
        allEntries.Clear(); entries.Clear();
        AddLog("已选择："+path);
        string note=Unity10.Is(path)?"Unity：读取剧本表，跳过音视频。":ProjectScanner.DescribeProject(path);
        if(!string.IsNullOrWhiteSpace(note)) AddLog(note);
        if(scan) ScanProject();
    }

    void ChooseExe(){ using(var f=new OpenFileDialog()){ f.Filter="游戏程序或生肉文本/字幕|*.exe;*.txt;*.md;*.srt;*.ass|游戏程序|*.exe|文本与字幕|*.txt;*.md;*.srt;*.ass|All|*.*"; if(Directory.Exists(Root)) f.InitialDirectory=Root; if(f.ShowDialog(this)==DialogResult.OK) SetProjectPath(f.FileName,true); } }
    void ChooseDir(){ using(var d=new FolderBrowserDialog()){ if(Directory.Exists(Root)) d.SelectedPath=Root; if(d.ShowDialog(this)==DialogResult.OK) SetProjectPath(d.SelectedPath,true); } }
    void OpenDir(){ if(Directory.Exists(Root)) Process.Start("explorer.exe", Root); }
    internal static string Issue(string s,string t){
        if(string.IsNullOrWhiteSpace(t)||s==t) return "漏翻";
        if(!PlaceholderProtector.Valid(s,t)) return "控制符异常";
        if(Regex.IsMatch(t,"[ぁ-んァ-ヶ]")) return "疑似残留假名";
        return "";
    }

    void AuditTranslations(){
        if(scanRunning||translationRunning||allEntries.Count==0||scannedRoot!=Root){
            MessageBox.Show(this,"请先完成当前项目扫描并等待任务结束。");return;
        }
        string root=Root;
        bool unity=Unity10.Is(root);
        var rows=allEntries.Where(e=>unity?Nani.Safe(e.Original):ProjectScanner.ShouldTranslateText(e.Original)).GroupBy(e=>e.Original).Select(g=>g.First()).ToList();
        var repair=rows.Where(e=>Issue(e.Original,e.Translation)!="").ToList();
        var problems=repair.ToDictionary(e=>e.Original,e=>Issue(e.Original,e.Translation));
        foreach(var e in allEntries){
            string note;
            if(problems.TryGetValue(e.Original,out note)) e.ReviewNote=note;
            else if(new[]{"漏翻","控制符异常","疑似残留假名"}.Contains(e.ReviewNote)) e.ReviewNote="";
        }
        string report="可翻译原文 "+rows.Count+" 条，疑似异常 "+repair.Count+" 条。\r\n"+
            string.Join("\r\n",problems.Values.GroupBy(x=>x).Select(g=>g.Key+" "+g.Count()+" 条"));
        AddLog(report);
        if(repair.Count==0){MessageBox.Show(this,report);return;}
        ShowReviewQueue();
        if(MessageBox.Show(this,report+"\r\n假名可能是人名。使用当前翻译引擎补翻以上条目？失败保留旧译，成功后请检查再写回。","查漏与补翻",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        var map=new Dictionary<string,string>(dict);
        var rev=new Dictionary<string,string>(reviewMap);
        foreach(var e in repair)map.Remove(e.Original);
        var cfg=translatorCfg;
        translationRunning=true;cancelRequested=false;UpdateStopButton();
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            string error="";
            try{Translator10.RunResumableTranslation(root,unity,repair,map,rev,cfg,()=>cancelRequested,p=>{},null,true);}
            catch(Exception ex){error=ex.Message;}
            BeginInvoke(new Action(delegate{
                translationRunning=false;UpdateStopButton();
                if(root!=Root)return;
                int ok=0;
                foreach(var e in repair){
                    string t;
                    if(!map.TryGetValue(e.Original,out t))continue;
                    dict[e.Original]=t;
                    string problem=Issue(e.Original,t);
                    if(problem=="")ok++;else rev[e.Original]=problem;
                }
                reviewMap=rev;ApplyDictToEntries();
                try{if(!unity)SaveDict();}catch(Exception ex){AddLog("保存失败："+ex.Message);}
                foreach(var e in allEntries)if(problems.ContainsKey(e.Original)&&!map.ContainsKey(e.Original))e.ReviewNote=problems[e.Original];
                ShowReviewQueue();
                AddLog("补翻通过 "+ok+"/"+repair.Count+"，请复核并写回。"+error);
            }));
        });
    }

    void LaunchGame(){
        try{if(Unity10.Is(Root))Unity10.CheckPlugins(Root);LaunchChecked();}
        catch(Exception ex){AddLog("启动失败："+ex.Message);MessageBox.Show(this,ex.Message,"启动失败");}
    }
    void LaunchChecked()
    {
        ProcessStartInfo psi = null;
        if(Unity10.Is(Root) && Unity10.Exe(Root)!=null)
        {
            try
            {
                var plan = Unity10.PrepareLaunchPlan(Root);
                if(!string.IsNullOrWhiteSpace(plan.Warning)) AddLog("启动提示：" + plan.Warning);
                if(!string.IsNullOrWhiteSpace(plan.Note)) AddLog(plan.Note);
                psi = new ProcessStartInfo(plan.ExePath){ WorkingDirectory = plan.WorkingDirectory };
            }
            catch(Exception ex){ AddLog("准备 Unity 启动失败：" + ex.Message); }
        }
        if(psi==null) psi=FindLaunchInfo();
        if(psi==null){ MessageBox.Show(this,"没找到可启动程序。 "); return; }
        var child=Process.Start(psi);
        if(child==null)throw new IOException("未获得启动进程，请检查游戏目录。");
        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            using(child){
                string note;
                try{note=child.WaitForExit(8000)?"启动进程已提前退出，退出码 "+child.ExitCode+"。若未进入游戏，请检查插件日志或启动器。":"启动进程已运行 8 秒。";}
                catch(Exception ex){note="无法检查运行状态："+ex.Message;}
                if(IsHandleCreated&&!IsDisposed)BeginInvoke(new Action(()=>AddLog(note)));
            }
        });
        AddLog("已请求启动："+Path.GetFileName(psi.FileName)+(string.IsNullOrWhiteSpace(psi.Arguments)?"":" "+psi.Arguments));
    }
    ProcessStartInfo FindLaunchInfo()
    {
        if(!Directory.Exists(Root)) return null;
        if(!string.IsNullOrWhiteSpace(selectedExe) && File.Exists(selectedExe)) return new ProcessStartInfo(selectedExe){WorkingDirectory=Path.GetDirectoryName(selectedExe)};
        string pyScript=Directory.GetFiles(Root,"*.py",SearchOption.TopDirectoryOnly).FirstOrDefault(f=>!Path.GetFileName(f).Equals("setup.py",StringComparison.OrdinalIgnoreCase));
        string pyw=Path.Combine(Root,"lib","py3-windows-x86_64","pythonw.exe");
        if(File.Exists(pyScript) && File.Exists(pyw)) return new ProcessStartInfo(pyw,"\""+pyScript+"\""){WorkingDirectory=Root};
        string py=Path.Combine(Root,"lib","py3-windows-x86_64","python.exe");
        if(File.Exists(pyScript) && File.Exists(py)) return new ProcessStartInfo(py,"\""+pyScript+"\""){WorkingDirectory=Root};
        string exe=FindLaunchExe();
        if(exe==null) return null;
        return new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe)};
    }
    string FindLaunchExe(){ if(!Directory.Exists(Root)) return null; var exes=Directory.GetFiles(Root,"*.exe",SearchOption.TopDirectoryOnly); return exes.OrderByDescending(f=>ScoreLaunchExe(f)).ThenByDescending(f=>new FileInfo(f).Length).FirstOrDefault(); }
    int ScoreLaunchExe(string f){ string n=Path.GetFileName(f).ToLowerInvariant(); int s=0; if(n.Contains("_chs")||n.Contains("chs")||n.Contains("汉化")||n.Contains("中文")) s+=100; if(n.Contains("开始")||n.Contains("start")) s+=30; if(n.Equals("game.exe")) s+=20; if(n.Contains("config")||n.Contains("setting")||n.Contains("update")) s-=50; return s; }

    public void UnityAction(bool remove)
    {
        try {
            
            state.Text=Unity10.Change(Root,remove,dict);
            AddLog(state.Text);
            SetStats("Unity Mono x64",remove?"已卸载":"XUnity 已安装",dict.Count+" 条缓存");
        } catch(Exception ex){ AddLog(ex.Message);MessageBox.Show(this,ex.Message); }
    }
    internal static void TranslateStory(string[] batch,Dictionary<string,string> map){
        var items = batch.Select((s, idx) => new TranslationBatchItem { Original = s, Scene = "story" }).ToList();
        var res = Translator10.TranslateBatchWithBisect(items, null, (lines, scene) => Translator10.CallGoogleWithRetry(lines, "ja", null), null);
        foreach(var kv in res) if(Nani.Pair(kv.Key, kv.Value.Item1)) map[kv.Key] = kv.Value.Item1;
    }
    void Hybrid(bool translate)
    {
        if(translationRunning){AddLog("正在预翻译，请等本次任务结束（可点「停止任务」安全中断）。");return;}
        if(scanRunning){pendingScanAction=delegate{Hybrid(translate);};AddLog("扫描后自动继续。");return;}
        if(scannedRoot!=Root){BeginScan(delegate{Hybrid(translate);});return;}
        string root=Root;
        ApplyDictToEntries();
        var items=allEntries.Where(x=>Nani.Safe(x.Original)).ToList();
        var work=items.Where(x=>!Nani.Pair(x.Original,x.Translation)).ToList();
        int doneBefore = items.Count - work.Count;
        string channelName = translatorCfg.UseLocalOnly
            ? ("纯本地 " + translatorCfg.LocalModel)
            : (translatorCfg.UseHybrid
                ? ("智能省钱双引擎 (" + translatorCfg.OpenAiModel + (translatorCfg.HasLocalEndpoint ? "+" + translatorCfg.LocalModel : "") + "+Google)")
                : (translatorCfg.UseOpenAi ? ("双API全精翻 (" + translatorCfg.OpenAiModel + (translatorCfg.HasLocalEndpoint ? "+" + translatorCfg.LocalModel : "") + ")") : "Google 免费通道"));
        string confirmMsg = "识别到 " + items.Count + " 条可用剧情文本：\n"
            + "• 已完成（断点/缓存自动跳过）：" + doneBefore + " 条\n"
            + "• 本次待译：" + work.Count + " 条\n\n"
            + (translate
                ? ("将通过【" + channelName + "】后台分批预翻译（每批实时写盘防大退丢失），并自动安装/刷新 XUnity（含 TMP 中文字体与无损共存）。\n中途可随时点「停止任务」或直接关闭，下次一键从断点续译。继续？")
                : "仅将当前已有 " + doneBefore + " 条译文写入 XUnity 词典并安装/刷新插件配置（不联网翻译）。继续？");
        if(MessageBox.Show(this, confirmMsg, "混合汉化 10.2.4", MessageBoxButtons.YesNo) != DialogResult.Yes) return;

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach(var kv in dict) if(Nani.Pair(kv.Key, kv.Value)) map[kv.Key] = kv.Value;
        var localReview = new Dictionary<string, string>(reviewMap, StringComparer.Ordinal);
        var cfgSnap = translatorCfg;
        var entrySnap = allEntries.ToList();

        cancelRequested = false;
        translationRunning = true;
        folderBox.ReadOnly = true;
        UpdateStopButton();
        BeginLiveTask("批量翻译", items.Count > 0 ? (double)doneBefore / items.Count : 0.0, doneBefore + " / " + items.Count + "（准备中...）");
        AddLog("启动混合汉化：总计 " + items.Count + " 条，已跳过 " + doneBefore + " 条，本次待译 " + work.Count + " 条（" + (translate ? channelName : "仅写回") + "）。");

        System.Threading.ThreadPool.QueueUserWorkItem(delegate{
            string installMsg = "", failure = "";
            BatchRunProgress run = null;
            try
            {
                installMsg = Unity10.Change(root, false, new Dictionary<string, string>());
                Nani.Save(root, map);
                if(translate && work.Count > 0)
                {
                    DateTime lastUi = DateTime.MinValue;
                    DateTime lastGridSync = DateTime.MinValue;
                    run = Translator10.RunResumableTranslation(
                        root, true, entrySnap, map, localReview, cfgSnap,
                        () => cancelRequested,
                        p =>
                        {
                            if((DateTime.UtcNow - lastUi).TotalMilliseconds < 350 && !p.Cancelled) return;
                            lastUi = DateTime.UtcNow;
                            bool syncGrid = (DateTime.UtcNow - lastGridSync).TotalSeconds >= 2.2;
                            if(syncGrid) lastGridSync = DateTime.UtcNow;
                            int totalDone = p.PreviouslyDone + p.SessionOk;
                            int pct = p.TotalUnique > 0 ? (int)(totalDone * 100L / p.TotalUnique) : 100;
                            Dictionary<string, string> snapLive = null, revLive = null;
                            if(syncGrid)
                            {
                                lock(map)
                                {
                                    snapLive = new Dictionary<string, string>(map, StringComparer.Ordinal);
                                    revLive = new Dictionary<string, string>(localReview, StringComparer.Ordinal);
                                }
                            }
                            try
                            {
                                BeginInvoke((Action)delegate
                                {
                                    double r = p.TotalUnique > 0 ? (double)totalDone / p.TotalUnique : 1.0;
                                    UpdateLiveTask(r, totalDone + " / " + p.TotalUnique + " (" + pct + "%) · 本次+" + p.SessionOk + " · [" + (p.CurrentScene ?? "") + "]");
                                    if(!showingRecentView)
                                        SetStats("混合汉化 (" + pct + "%)", "总进度 " + totalDone + "/" + p.TotalUnique + " (本次+" + p.SessionOk + ")", "失败 " + p.SessionFail + " / 校对 " + p.ReviewCount);
                                    state.Text = "断点续译中 [" + (p.CurrentScene ?? "") + "]：已译 " + totalDone + "/" + p.TotalUnique + "（每批已实时落盘，可随时停止）";
                                    if(snapLive != null)
                                    {
                                        foreach(var kv in snapLive) dict[kv.Key] = kv.Value;
                                        if(revLive != null) reviewMap = revLive;
                                        UpdateReviewBadge();
                                        ApplyDictToPreview();
                                    }
                                });
                            }
                            catch { }
                        });
                }
            }
            catch(Exception ex){ failure = "任务异常：" + ex.Message; }

            if(!string.IsNullOrEmpty(installMsg))
            {
                try { Nani.Save(root, map); }
                catch(Exception ex){ failure = "词典保存失败：" + ex.Message; }
            }
            try { ExportLunaRengongJson(root, map); } catch { }

            BeginInvoke((Action)delegate{
                translationRunning = false;
                cancelRequested = false;
                folderBox.ReadOnly = false;
                UpdateStopButton();
                if(Root != root) return;
                foreach(var kv in map) dict[kv.Key] = kv.Value;
                reviewMap = localReview;
                ApplyDictToEntries();
                ApplyCurrentFilter();
                RecordCurrentProject();
                int totalDone = items.Count(x => Nani.Pair(x.Original, x.Translation));
                int left = Math.Max(0, items.Count - totalDone);
                int pctFinal = items.Count > 0 ? (int)(totalDone * 100L / items.Count) : 100;
                EndLiveTask(items.Count > 0 ? (double)totalDone / items.Count : 1.0, ((run != null && run.Cancelled) ? "已停止并保存断点：" : "翻译完成：") + totalDone + " / " + items.Count + " (" + pctFinal + "%)", run != null && run.Cancelled);
                SetStats("Unity / XUnity", "已译 " + totalDone + "/" + items.Count, "待译 " + left + " / 校对 " + reviewMap.Count);
                if(!string.IsNullOrEmpty(installMsg)) AddLog(installMsg);
                AddLog("已同步生成 XUnity 词典与 LunaTranslator 本地词典（Hanhua10-Luna.json）。");
                string prefix = (run != null && run.Cancelled) ? "已安全停止并保存断点：" : (string.IsNullOrEmpty(failure) ? "混合汉化完成：" : failure + " | ");
                AddLog(prefix + "总已译 " + totalDone + "/" + items.Count + "，剩余 " + left + " 条" + (reviewMap.Count > 0 ? "，校对队列 " + reviewMap.Count + " 条" : "") + (left > 0 ? "。下次点击「一键汉化」自动从断点续译。" : "。"));
                LogLastInterfaceError(run, run != null && run.Cancelled);
            });
        });
    }

    void OneClick()
    {
        if(Unity10.Is(Root)){Hybrid(true);return;}
        if(!Directory.Exists(Root)){ MessageBox.Show(this,"请先选择游戏目录。 "); return; }
        if(!scanRunning && allEntries.Count>0 && string.Equals(scannedRoot,Root,StringComparison.OrdinalIgnoreCase))
        {
            AddLog("复用当前扫描结果："+allEntries.Count+" 条，不再重复扫描。 ");
            autoWriteAfterTranslate=true;
            AutoTranslate();
            return;
        }
        BeginScan(delegate{
            if(allEntries.Count==0){ AddLog("没有扫描到可翻译文本，建议使用手动OCR或SRPGHook。 "); return; }
            autoWriteAfterTranslate=true;
            AutoTranslate();
        });
    }


    void TryUnpackRenPyArchives()
    {
        string game=Path.Combine(Root,"game");
        if(!Directory.Exists(game)) return;
        var archives=Directory.GetFiles(game,"*.rpa",SearchOption.TopDirectoryOnly);
        if(archives.Length==0) return;
        string outDir=Path.Combine(Root,"codex_unpacked_cache");
        if(IsRpaCacheFresh(archives,outDir)) { AddLog("RPA 已解包，跳过重复解包。 "); return; }
        string py=FindRenPyPython();
        if(string.IsNullOrWhiteSpace(py)){ AddLog("RenPy 检测到 RPA，但没找到随游戏附带的 python.exe，暂不能自动解包。 "); return; }
        Directory.CreateDirectory(outDir);
        string script=Path.Combine(Path.GetTempPath(),"codex_rpa_extract.py");
        File.WriteAllText(script,RenPyExtractorScript(),new UTF8Encoding(false));
        foreach(var rpa in archives)
        {
            try
            {
                var p=new Process();
                p.StartInfo.FileName=py;
                p.StartInfo.Arguments="\""+script+"\" \""+rpa+"\" \""+outDir+"\"";
                p.StartInfo.UseShellExecute=false;
                p.StartInfo.RedirectStandardOutput=true;
                p.StartInfo.RedirectStandardError=true;
                p.StartInfo.CreateNoWindow=true;
                p.Start();
                string stdout=p.StandardOutput.ReadToEnd();
                string stderr=p.StandardError.ReadToEnd();
                p.WaitForExit(120000);
                string msg=(stdout+" "+stderr).Trim();
                if(msg.Length>240) msg=msg.Substring(0,240);
                AddLog("RPA解包："+Path.GetFileName(rpa)+" -> "+msg);
            }
            catch(Exception ex){ AddLog("RPA解包失败："+ex.Message); }
        }
    }

    bool IsRpaCacheFresh(string[] archives,string outDir)
    {
        try
        {
            if(!Directory.Exists(outDir)) return false;
            var unpacked=Directory.GetFiles(outDir,"*.*",SearchOption.AllDirectories)
                .Where(f=>f.EndsWith(".rpy",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".rpym",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                .ToList();
            if(unpacked.Count==0) return false;
            DateTime newestArchive=archives.Select(File.GetLastWriteTimeUtc).Max();
            DateTime newestUnpacked=unpacked.Select(File.GetLastWriteTimeUtc).Max();
            return newestUnpacked>=newestArchive;
        }
        catch{ return false; }
    }

    string FindRenPyPython()
    {
        string[] names={"python.exe","pythonw.exe"};
        string lib=Path.Combine(Root,"lib");
        if(Directory.Exists(lib))
        {
            foreach(var n in names)
            {
                var f=Directory.GetFiles(lib,n,SearchOption.AllDirectories).FirstOrDefault();
                if(f!=null) return f;
            }
        }
        return null;
    }

    string RenPyExtractorScript()
    {
        return @"import os, sys, zlib, pickle
rpa=sys.argv[1]
out=sys.argv[2]
want=('.rpy','.rpym','.txt','.json')
count=0
with open(rpa,'rb') as f:
    header=f.readline().decode('latin-1').strip().split()
    if len(header)<3 or not header[0].startswith('RPA-'):
        print('not-rpa')
        sys.exit(2)
    off=int(header[1],16)
    key=int(header[2],16) if len(header)>2 else 0
    f.seek(off)
    index=pickle.loads(zlib.decompress(f.read()))
    for name, entries in index.items():
        if not name.lower().endswith(want):
            continue
        safe=name.replace('\\','/')
        target=os.path.abspath(os.path.join(out,safe))
        if not target.startswith(os.path.abspath(out)):
            continue
        os.makedirs(os.path.dirname(target),exist_ok=True)
        with open(target,'wb') as w:
            for item in entries:
                o=item[0]^key
                l=item[1]^key
                prefix=item[2] if len(item)>2 else b''
                f.seek(o)
                w.write(prefix+f.read(l))
        count+=1
print('extracted=%d'%count)
";
    }

    bool IsSrpg(){ return Directory.Exists(Root) && (File.Exists(Path.Combine(Root,"data.dts")) || File.Exists(Path.Combine(Root,"runtime.rts"))); }
    bool IsRenPy(){ return ProjectScanner.IsRenPyRoot(Root); }

    void ScanProject(){ BeginScan(null); }
    void BeginScan(Action after)
    {
        if(translationRunning){AddLog("请先等待翻译结束。");return;}
        if(!Directory.Exists(Root)){ MessageBox.Show(this,"请先选择游戏目录。 "); return; }
        if(scanRunning)
        {
            if(after!=null) pendingScanAction=after;
            AddLog("后台扫描正在进行，完成后会继续当前操作。 ");
            return;
        }
        string root=Root;
        int generation=++scanGeneration;
        cancelRequested = false;
        scanRunning=true;
        UpdateStopButton();
        var watch=Stopwatch.StartNew();
        bool isDoc = !string.IsNullOrEmpty(selectedDocFile) && File.Exists(selectedDocFile);
        string docFile = isDoc ? selectedDocFile : "";
        bool unity = !isDoc && Unity10.Is(root);
        Dictionary<string,string> cacheSnapshot=new Dictionary<string,string>(StringComparer.Ordinal);
        Dictionary<string,string> reviewSnapshot=new Dictionary<string,string>(StringComparer.Ordinal);
        string cacheFile=null,localFile=null;
        try{
            if(unity){
                cacheFile=GlobalDictPath();
                localFile=Path.Combine(root,"AutoTranslatorDict.json");
            }else{
                LoadDictQuiet();
                if(!isDoc && IsRenPy()) TryUnpackRenPyArchives();
                cacheSnapshot=new Dictionary<string,string>(dict, StringComparer.Ordinal);
            }
        }catch(Exception ex){scanRunning=false;pendingScanAction=null;UpdateStopButton();AddLog("读取项目失败："+ex.Message);return;}
        Func<bool> isCancelled = () => cancelRequested || generation != scanGeneration;
        Action<string> report=delegate(string msg){
            if(IsDisposed||!IsHandleCreated)return;
            BeginInvoke((Action)delegate{
                if(generation!=scanGeneration||!scanRunning)return;
                SetStats(isDoc ? "文本/字幕" : (unity?"Unity":"项目扫描"),msg,watch.Elapsed.TotalSeconds.ToString("0.0")+" 秒");
                AddLog(msg+" · "+watch.ElapsedMilliseconds+" ms");
            });
        };
        SetStats(isDoc ? Path.GetFileName(docFile) : Path.GetFileName(root),"准备扫描","后台运行");
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            List<TextEntry> scanned=null; Exception error=null; int journalReplayed = 0; ResumeCheckpoint cp = null;
            try{
                if(isDoc){
                    report("解析生肉文本/字幕 · " + Path.GetFileName(docFile));
                    journalReplayed = ResumeJournal.ReplayInto(root, false, cacheSnapshot, reviewSnapshot);
                    cp = ResumeJournal.LoadCheckpoint(root, false);
                    scanned = DocTranslator.ScanDocument(docFile, cacheSnapshot);
                }else if(unity){
                    report("提取剧本 · data.unity3d / assets");
                    scanned=Nani.Scan(root, isCancelled);
                    if(!isCancelled())
                    {
                        report("已提取 "+scanned.Count+" 条，匹配缓存与断点日志");
                        foreach(string f in new[]{cacheFile,localFile}){
                            if(!File.Exists(f) || isCancelled())continue;
                            try{
                                var js=new JavaScriptSerializer{MaxJsonLength=int.MaxValue};
                                var source=js.Deserialize<Dictionary<string,string>>(File.ReadAllText(f));
                                if(source!=null)
                                    foreach(var item in scanned){
                                        string v;
                                        if(source.TryGetValue(item.Original,out v)&&Nani.Pair(item.Original,v))cacheSnapshot[item.Original]=v;
                                    }
                            }catch(Exception ex){report("跳过不可读缓存："+ex.Message);}
                        }
                        var scannedKeySet = new HashSet<string>(scanned.Select(x => x.Original), StringComparer.Ordinal);
                        Nani.Load(root, cacheSnapshot, scannedKeySet);
                        journalReplayed = ResumeJournal.ReplayInto(root, true, cacheSnapshot, reviewSnapshot);
                        cp = ResumeJournal.LoadCheckpoint(root, true);
                    }
                }else{
                    report("筛选文本文件");
                    journalReplayed = ResumeJournal.ReplayInto(root, false, cacheSnapshot, reviewSnapshot);
                    cp = ResumeJournal.LoadCheckpoint(root, false);
                    scanned=ProjectScanner.Scan(root,cacheSnapshot,isCancelled);
                }
            }
            catch(Exception ex){ error=ex; }
            try
            {
                BeginInvoke((Action)(delegate
                {
                    if(generation!=scanGeneration) return;
                    scanRunning=false;
                    UpdateStopButton();
                    if(cancelRequested){ cancelRequested=false; pendingScanAction=null; SetStats("扫描已停止","已取消",""); AddLog("后台扫描已手动停止。"); return; }
                    if(error!=null){pendingScanAction=null;SetStats("扫描失败","请检查资源格式",""); AddLog("扫描失败："+error.Message); return; }
                    if(Root!=root){pendingScanAction=null;AddLog("目录已更换，忽略旧扫描结果。");return;}
                    if(unity)dict=cacheSnapshot;
                    else foreach(var kv in cacheSnapshot) dict[kv.Key]=kv.Value;
                    reviewMap = reviewSnapshot;
                    allEntries=scanned??new List<TextEntry>();
                    scannedRoot=root;
                    ApplyDictToEntries();
                    ApplyCurrentFilter();
                    SetProjectStats();
                    RecordCurrentProject();
                    AddLog("扫描完成，用时 "+watch.Elapsed.TotalSeconds.ToString("0.00")+" 秒，完整数据 "+allEntries.Count+" 条，表格预览 "+Math.Min(PreviewLimit,allEntries.Count)+" 条。 ");
                    if(isDoc)
                    {
                        int doneCnt = allEntries.Count(x => !string.IsNullOrWhiteSpace(x.Translation));
                        AddLog("生肉文本模式：" + Path.GetFileName(docFile) + "，已译 " + doneCnt + "/" + allEntries.Count + "，点「一键汉化」继续翻译，点「写回游戏」输出 _中文 成品。");
                    }
                    else if(Unity10.Is(root))
                    {
                        int safeCnt = allEntries.Count(x=>Nani.Safe(x.Original));
                        int doneCnt = allEntries.Count(x=>Nani.Pair(x.Original,x.Translation));
                        AddLog("混合模式：可预译 "+safeCnt+" 条，已有有效译文 "+doneCnt+" 条"+(journalReplayed>0?"（含断点日志恢复 "+journalReplayed+" 条）":"")+"。");
                        if(Unity10.NeedsAsciiLaunch(root, Unity10.Exe(root)))
                            AddLog("路径提醒：目录或 EXE 含非 ASCII 字符，请通过本工具「启动游戏」自动启用纯 ASCII 零占用代理。");
                    }
                    else if(journalReplayed > 0 || cp != null)
                    {
                        int doneCnt = allEntries.Count(x => !string.IsNullOrWhiteSpace(x.Translation));
                        AddLog("检测到断点进度：已译 "+doneCnt+"/"+allEntries.Count+"（含断点日志 "+journalReplayed+" 条），再次翻译将自动跳过已完成条目。");
                    }
                    if(allEntries.Count==0){ string note=Unity10.Is(root)?"未识别到兼容剧本，可使用 XUnity 实时模式。":ProjectScanner.DescribeProject(root); if(!string.IsNullOrWhiteSpace(note)) AddLog(note); }
                    Action continuation=after??pendingScanAction; pendingScanAction=null;
                    if(continuation!=null) continuation();
                }));
            }
            catch(InvalidOperationException){if(generation==scanGeneration){scanRunning=false;pendingScanAction=null;UpdateStopButton();}}
        });
    }

    bool LoadDictQuiet()
    {
        dict.Clear();
        int before=0;
        try
        {
            string global=GlobalDictPath();
            if(File.Exists(global)) { LoadDictFile(global); AddLog("已读取全局缓存："+dict.Count+" 条"); }
            before=dict.Count;
            string json=FindDictJson();
            if(json!=null) { LoadDictFile(json); AddLog("已读取项目字典："+Path.GetFileName(json)+" / 合并后 "+dict.Count+" 条"); }
            return dict.Count>0;
        }
        catch(Exception ex){ AddLog("读取译文字典失败："+ex.Message); return before>0; }
    }
    string FindDictJson(){ if(!Directory.Exists(Root)) return null; var files=Directory.GetFiles(Root,"*.json",SearchOption.TopDirectoryOnly); var auto=files.FirstOrDefault(f=>Path.GetFileName(f).Equals("AutoTranslatorDict.json",StringComparison.OrdinalIgnoreCase)); if(auto!=null) return auto; return files.Where(ProjectScanner.IsDictionaryLikeFile).OrderByDescending(f=>new FileInfo(f).Length).FirstOrDefault(); }
    string GlobalDictPath(){ string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexHanhua"); Directory.CreateDirectory(dir); return Path.Combine(dir,"translation_cache.json"); }
    void LoadDictFile(string file)
    {
        var ser=new JavaScriptSerializer(); ser.MaxJsonLength=int.MaxValue;
        var raw=ser.DeserializeObject(File.ReadAllText(file,Encoding.UTF8)) as Dictionary<string,object>;
        if(raw==null) throw new Exception("不是 原文->译文 JSON");
        foreach(var kv in raw){ if(kv.Value!=null && !string.IsNullOrWhiteSpace(kv.Key)) dict[kv.Key]=kv.Value.ToString(); }
    }

    void ImportDict()
    {
        if(translationRunning){ MessageBox.Show(this, "当前正在翻译/校对中，请先停止任务再导入译文，避免被后台快照覆盖。"); return; }
        using(var f=new OpenFileDialog())
        {
            f.Filter="译文文件|*.json;*.tsv;*.csv;*.txt|JSON|*.json|TSV/CSV/TXT|*.tsv;*.csv;*.txt|All|*.*";
            f.Multiselect=true;
            if(Directory.Exists(Root)) f.InitialDirectory=Root;
            if(f.ShowDialog(this)!=DialogResult.OK) return;
            ImportTranslationFiles(f.FileNames,false);
        }
    }
    void ImportTsv()
    {
        if(translationRunning){ MessageBox.Show(this, "当前正在翻译/校对中，请先停止任务再导入译文，避免被后台快照覆盖。"); return; }
        using(var f=new OpenFileDialog())
        {
            f.Filter="TSV/CSV/TXT|*.tsv;*.csv;*.txt|All|*.*";
            f.Multiselect=true;
            if(Directory.Exists(Root)) f.InitialDirectory=Root;
            if(f.ShowDialog(this)!=DialogResult.OK) return;
            ImportTranslationFiles(f.FileNames,false);
        }
    }
    void ImportTranslationFiles(IEnumerable<string> files,bool dropped)
    {
        int before=dict.Count,loaded=0,failed=0;
        foreach(string file in files)
        {
            try
            {
                string ext=Path.GetExtension(file).ToLowerInvariant();
                if(ext==".json") LoadFlexibleJsonFile(file);
                else if(ext==".tsv"||ext==".csv"||ext==".txt") LoadDelimitedFile(file);
                else throw new Exception("不支持的格式 "+ext);
                loaded++;
                AddLog("已识别译文文件："+Path.GetFileName(file));
            }
            catch(Exception ex){ failed++; AddLog("导入失败："+Path.GetFileName(file)+" / "+ex.Message); }
        }
        ApplyDictToEntries();
        if(loaded>0) SaveDict();
        int added=Math.Max(0,dict.Count-before);
        string prefix=dropped?"拖入译文完成":"导入译文完成";
        AddLog(prefix+"：文件 "+loaded+" 个，新增 "+added+" 条，缓存共 "+dict.Count+" 条"+(failed>0?"，失败 "+failed+" 个":"")+"。 ");
    }
    void LoadFlexibleJsonFile(string file)
    {
        var ser=new JavaScriptSerializer(); ser.MaxJsonLength=int.MaxValue;
        object raw=ser.DeserializeObject(File.ReadAllText(file,Encoding.UTF8));
        int count=ImportJsonNode(raw);
        if(count==0) throw new Exception("未识别到原文和译文");
    }
    int ImportJsonNode(object node)
    {
        var map=node as Dictionary<string,object>;
        if(map!=null)
        {
            string source=FindJsonString(map,new[]{"原文","original","source","src","old"});
            string target=FindJsonString(map,new[]{"译文","translation","translated","target","dst","new"});
            if(!string.IsNullOrWhiteSpace(source)&&!string.IsNullOrWhiteSpace(target)){ dict[source]=target; return 1; }
            bool flat=map.Count>0 && map.All(kv=>kv.Value==null||kv.Value is string||kv.Value is int||kv.Value is long||kv.Value is double||kv.Value is decimal||kv.Value is bool);
            int n=0;
            if(flat)
            {
                foreach(var kv in map) if(kv.Value!=null&&!string.IsNullOrWhiteSpace(kv.Key)&&!string.IsNullOrWhiteSpace(kv.Value.ToString())){ dict[kv.Key]=kv.Value.ToString(); n++; }
                return n;
            }
            foreach(var value in map.Values) n+=ImportJsonNode(value);
            return n;
        }
        var array=node as object[];
        if(array!=null){ int n=0; foreach(object value in array) n+=ImportJsonNode(value); return n; }
        var list=node as System.Collections.ArrayList;
        if(list!=null){ int n=0; foreach(object value in list) n+=ImportJsonNode(value); return n; }
        return 0;
    }
    string FindJsonString(Dictionary<string,object> map,string[] names)
    {
        foreach(string name in names)
            foreach(var kv in map)
                if(kv.Key.Equals(name,StringComparison.OrdinalIgnoreCase)&&kv.Value!=null) return kv.Value.ToString();
        return null;
    }
    void LoadTsvFile(string file){ LoadDelimitedFile(file); }
    void LoadDelimitedFile(string file)
    {
        string[] lines=File.ReadAllLines(file,Encoding.UTF8);
        string first=lines.FirstOrDefault(line=>!string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith("#") && !line.TrimStart().StartsWith("//"));
        if(first==null) throw new Exception("文件为空");
        // Support XUnity key=value .txt directly
        if(Path.GetExtension(file).Equals(".txt", StringComparison.OrdinalIgnoreCase) && !first.Contains("\t") && first.Contains("="))
        {
            int kvImported = 0;
            foreach(string line in lines)
            {
                string k, v;
                if(XUnityCodec.TrySplitPair(line, out k, out v) && !string.IsNullOrWhiteSpace(v) && k != v)
                {
                    dict[k] = v;
                    kvImported++;
                }
            }
            if(kvImported > 0) return;
        }
        char delimiter=first.Contains("\t")?'\t':',';
        var header=ParseDelimitedLine(first,delimiter);
        int sourceIndex=FindHeaderIndex(header,new[]{"原文","original","source","src","old"});
        int targetIndex=FindHeaderIndex(header,new[]{"译文","translation","translated","target","dst","new"});
        bool hasHeader=sourceIndex>=0&&targetIndex>=0;
        if(!hasHeader){ sourceIndex=0; targetIndex=1; }
        int start=hasHeader?Array.IndexOf(lines,first)+1:0, imported=0;
        for(int i=start;i<lines.Length;i++)
        {
            if(string.IsNullOrWhiteSpace(lines[i])) continue;
            var p=ParseDelimitedLine(lines[i],delimiter);
            if(sourceIndex>=p.Count||targetIndex>=p.Count) continue;
            string source=p[sourceIndex].Trim(),target=p[targetIndex].Trim();
            if(source.Length==0||target.Length==0) continue;
            dict[source]=target; imported++;
        }
        if(imported==0) throw new Exception("未识别到有效的原文/译文列");
    }
    int FindHeaderIndex(List<string> header,string[] names)
    {
        for(int i=0;i<header.Count;i++) foreach(string name in names) if(header[i].Trim().Equals(name,StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
    List<string> ParseDelimitedLine(string line,char delimiter)
    {
        var result=new List<string>(); var cell=new StringBuilder(); bool quoted=false;
        for(int i=0;i<line.Length;i++)
        {
            char ch=line[i];
            if(ch=='\"')
            {
                if(quoted&&i+1<line.Length&&line[i+1]=='\"'){ cell.Append('\"'); i++; }
                else quoted=!quoted;
            }
            else if(ch==delimiter&&!quoted){ result.Add(cell.ToString()); cell.Length=0; }
            else cell.Append(ch);
        }
        result.Add(cell.ToString()); return result;
    }
    void ApplyDictToEntries()
    {
        foreach(var e in allEntries)
        {
            string t;
            if(dict.TryGetValue(e.Original,out t) && !string.IsNullOrWhiteSpace(t))
            {
                e.Translation=t;
                e.Status="已译";
            }
            string rev;
            e.ReviewNote = reviewMap.TryGetValue(e.Original, out rev) ? rev : "";
        }
        grid.Refresh();
        SetProjectStats();
    }

    void ApplyDictToPreview()
    {
        foreach(var e in entries)
        {
            string t;
            if(dict.TryGetValue(e.Original,out t) && !string.IsNullOrWhiteSpace(t))
            {
                e.Translation=t;
                e.Status="已译";
            }
            string rev;
            e.ReviewNote = reviewMap.TryGetValue(e.Original, out rev) ? rev : "";
        }
        grid.Refresh();
    }

    internal static void ExportLunaRengongJson(string root, Dictionary<string, string> map)
    {
        if(string.IsNullOrWhiteSpace(root) || !Directory.Exists(root) || map == null || map.Count == 0) return;
        var filtered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach(var kv in map)
        {
            if(string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value) || kv.Key == kv.Value) continue;
            filtered[kv.Key] = kv.Value;
        }
        if(filtered.Count == 0) return;
        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        string path = Path.Combine(root, "Hanhua10-Luna.json");
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, ser.Serialize(filtered), new UTF8Encoding(false));
        if(File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }

    void AutoTranslate()
    {
        if(Unity10.Is(Root)){Hybrid(true);return;}
        if(translationRunning){ AddLog("自动翻译正在运行，请勿重复启动（可点「停止任务」安全中断）。 "); return; }
        if(allEntries.Count==0){ BeginScan(AutoTranslate); return; }
        ApplyDictToEntries();
        var unique=allEntries.Where(e=>string.IsNullOrWhiteSpace(e.Translation) && ProjectScanner.ShouldTranslateText(e.Original))
            .Select(e=>e.Original).Distinct().ToList();
        if(unique.Count==0)
        {
            SetStats(Path.GetFileName(Root),"翻译完成：无需新增",dict.Count+" 条缓存可直接写回");
            state.Text="翻译完成：扫描内容均已有中文缓存，正在进入写回。";
            AddLog("没有需要重新翻译的文本，直接使用已有缓存。 ");
            if(autoWriteAfterTranslate){ autoWriteAfterTranslate=false; WriteBack(); }
            return;
        }
        string root = Root;
        string channelName = translatorCfg.UseLocalOnly
            ? ("纯本地 " + translatorCfg.LocalModel)
            : (translatorCfg.UseHybrid
                ? ("智能省钱双引擎 (" + translatorCfg.OpenAiModel + (translatorCfg.HasLocalEndpoint ? "+" + translatorCfg.LocalModel : "") + "+Google)")
                : (translatorCfg.UseOpenAi ? ("双API全精翻 (" + translatorCfg.OpenAiModel + (translatorCfg.HasLocalEndpoint ? "+" + translatorCfg.LocalModel : "") + ")") : "Google 免费通道"));
        var mapSnap = new Dictionary<string, string>(dict, StringComparer.Ordinal);
        var revSnap = new Dictionary<string, string>(reviewMap, StringComparer.Ordinal);
        var entrySnap = allEntries.ToList();
        var cfgSnap = translatorCfg;
        cancelRequested = false;
        translationRunning = true;
        UpdateStopButton();
        BeginLiveTask("批量翻译", 0.0, "0 / " + unique.Count + "（正在请求模型...）");
        AddLog("开始断点续译（" + channelName + "）：本次待译 " + unique.Count + " 条（每批实时落盘防大退丢失，绝不转发未授权服务）。");
        state.Text = "自动翻译中：0/" + unique.Count;
        SetStats(Path.GetFileName(root), "翻译进度：0/" + unique.Count, "断点保护已开启");

        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            DateTime lastUi = DateTime.MinValue;
            DateTime lastGridSync = DateTime.MinValue;
            BatchRunProgress run = Translator10.RunResumableTranslation(
                root, false, entrySnap, mapSnap, revSnap, cfgSnap,
                () => cancelRequested,
                p =>
                {
                    if((DateTime.UtcNow - lastUi).TotalMilliseconds < 350 && !p.Cancelled) return;
                    lastUi = DateTime.UtcNow;
                    bool syncGrid = (DateTime.UtcNow - lastGridSync).TotalSeconds >= 2.2;
                    if(syncGrid) lastGridSync = DateTime.UtcNow;
                    int totalDone = p.PreviouslyDone + p.SessionOk;
                    Dictionary<string, string> snapLive = null, revLive = null;
                    if(syncGrid)
                    {
                        lock(mapSnap)
                        {
                            snapLive = new Dictionary<string, string>(mapSnap, StringComparer.Ordinal);
                            revLive = new Dictionary<string, string>(revSnap, StringComparer.Ordinal);
                        }
                    }
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            double r = p.TotalUnique > 0 ? (double)totalDone / p.TotalUnique : 1.0;
                            int pct = p.TotalUnique > 0 ? (int)(totalDone * 100L / p.TotalUnique) : 100;
                            UpdateLiveTask(r, totalDone + " / " + p.TotalUnique + " (" + pct + "%) · 本次+" + p.SessionOk);
                            if(!showingRecentView)
                                SetStats(Path.GetFileName(root), "总进度 " + totalDone + "/" + p.TotalUnique + " (本次+" + p.SessionOk + ")", "失败 " + p.SessionFail + " / 校对 " + p.ReviewCount);
                            state.Text = "自动翻译中（断点已实时写入）：已译 " + totalDone + "/" + p.TotalUnique;
                            if(snapLive != null)
                            {
                                foreach(var kv in snapLive) dict[kv.Key] = kv.Value;
                                if(revLive != null) reviewMap = revLive;
                                UpdateReviewBadge();
                                ApplyDictToPreview();
                            }
                        });
                    }
                    catch { }
                });
            try { ExportLunaRengongJson(root, mapSnap); } catch { }

            try
            {
                BeginInvoke((Action)delegate
                {
                    translationRunning = false;
                    bool wasCancelled = cancelRequested || (run != null && run.Cancelled);
                    cancelRequested = false;
                    UpdateStopButton();
                    foreach(var kv in mapSnap) dict[kv.Key] = kv.Value;
                    reviewMap = revSnap;
                    ApplyDictToEntries();
                    SaveDict();
                    ApplyCurrentFilter();
                    RecordCurrentProject();
                    int totalDone = run != null ? (run.PreviouslyDone + run.SessionOk) : 0;
                    int totalAll = run != null ? run.TotalUnique : unique.Count;
                    int pctDone = totalAll > 0 ? (int)(totalDone * 100L / totalAll) : 100;
                    EndLiveTask(totalAll > 0 ? (double)totalDone / totalAll : 1.0, (wasCancelled ? "已停止并保存断点：" : "翻译完成：") + totalDone + " / " + totalAll + " (" + pctDone + "%)", wasCancelled);
                    SetStats(Path.GetFileName(root), (wasCancelled ? "已停止并存断点：" : "翻译完成：") + totalDone + "/" + totalAll, "本次+" + (run != null ? run.SessionOk : 0) + " / 失败 " + (run != null ? run.SessionFail : 0));
                    AddLog((wasCancelled ? "翻译已安全暂停并保存断点：" : "翻译完成：") + "累计 " + totalDone + "/" + totalAll + "，本次新增 " + (run != null ? run.SessionOk : 0) + "，失败 " + (run != null ? run.SessionFail : 0) + "，校对队列 " + reviewMap.Count + "。已同步生成 Hanhua10-Luna.json。");
                    LogLastInterfaceError(run, wasCancelled);
                    state.Text = (wasCancelled ? "已暂停（下次自动跳过已译）：" : "自动翻译完成：") + totalDone + "/" + totalAll;
                    if(autoWriteAfterTranslate && !wasCancelled){ autoWriteAfterTranslate = false; WriteBack(); }
                    else autoWriteAfterTranslate = false;
                });
            }
            catch { translationRunning = false; cancelRequested = false; }
        });
    }

    internal static string GoogleTranslate(string text,string language="auto")
    {
        string url="https://translate.googleapis.com/translate_a/single?client=gtx&sl="+language+"&tl=zh-CN&dt=t&q="+Uri.EscapeDataString(text);
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.Timeout=15000; req.ReadWriteTimeout=15000; req.UserAgent="Mozilla/5.0";
        using(var resp=(HttpWebResponse)req.GetResponse())
        using(var sr=new StreamReader(resp.GetResponseStream(),Encoding.UTF8))
        {
            string json=sr.ReadToEnd();
            var ser=new JavaScriptSerializer();
            var arr=ser.DeserializeObject(json) as object[];
            if(arr!=null && arr.Length>0)
            {
                var a0=arr[0] as object[];
                if(a0!=null)
                {
                    var sb=new StringBuilder();
                    foreach(var part in a0)
                    {
                        var p=part as object[];
                        if(p!=null && p.Length>0 && p[0]!=null) sb.Append(p[0].ToString());
                    }
                    return sb.ToString();
                }
            }
        }
        return "";
    }

    int WriteBackRenPy()
    {
        string game=Path.Combine(Root,"game");
        if(!Directory.Exists(game)) return 0;
        var pairs=allEntries.Where(e=>IsSafeTranslationPair(e))
            .GroupBy(e=>e.Original).Select(g=>g.First()).ToList();
        if(pairs.Count==0){ AddLog("RenPy 写回：没有译文可写。 "); return 0; }
        string tl=Path.Combine(game,"tl","schinese"); Directory.CreateDirectory(tl);
        string outp=Path.Combine(tl,"codex_strings.rpy");
        var lines=new List<string>();
        var existingStrings=ReadRenPyStringKeys(Path.Combine(game,"tl","schinese"));
        lines.Add("# Generated by 一键汉化 10.2 混合版");
        lines.Add("translate schinese strings:");
        lines.Add("");
        foreach(var e in pairs.Where(e=>!existingStrings.Contains(e.Original)))
        {
            lines.Add("    old \""+EscapeRenPy(e.Original)+"\"");
            lines.Add("    new \""+EscapeRenPy(SanitizeRenPyTranslation(e.Original,e.Translation))+"\"");
            lines.Add("");
        }
        File.WriteAllLines(outp,lines.ToArray(),new UTF8Encoding(true));
        string auto=Path.Combine(game,"codex_auto_language.rpy");
        File.WriteAllText(auto,
            "init -999 python:\r\n"+
            "    try:\r\n"+
            "        config.default_language = 'schinese'\r\n"+
            "    except Exception:\r\n"+
            "        pass\r\n\r\n"+
            "init 1000 python:\r\n"+
            "    try:\r\n"+
            "        renpy.change_language('schinese', force=True)\r\n"+
            "    except Exception as error:\r\n"+
            "        renpy.log(\"Codex language activation skipped: %r\" % error)\r\n",
            new UTF8Encoding(true));
        WriteRenPyFontFix(game);
        int dialogueBlocks=WriteRenPyDialogueBlocks(game,pairs);
        InvalidateGeneratedRenPyCache(game);
        int patched=PatchRenPySourceFiles(pairs);
        lastRenPyDialogueBlocks=dialogueBlocks;
        lastRenPyLanguageReady=File.Exists(auto)&&File.ReadAllText(auto,Encoding.UTF8).Contains("change_language('schinese'");
        lastRenPyFontReady=File.Exists(Path.Combine(game,"codex_dialogue_fix.rpy"));
        lastRenPyVerification="对话块 "+dialogueBlocks+" 个 / 语言激活 "+(lastRenPyLanguageReady?"通过":"失败")+
            " / 中文字体 "+(lastRenPyFontReady?"通过":"失败");
        AddLog("RenPy 写回校验："+lastRenPyVerification);
        AddLog("RenPy 写回："+pairs.Count+" 条；对话块 "+dialogueBlocks+" 个；脚本替换 "+patched+" 处");
        return pairs.Count+dialogueBlocks+patched;
    }

    void InvalidateGeneratedRenPyCache(string game)
    {
        string[] compiled={
            Path.Combine(game,"tl","schinese","codex_strings.rpyc"),
            Path.Combine(game,"tl","schinese","codex_dialogues.rpyc"),
            Path.Combine(game,"tl","schinese","codex_font_fix.rpyc"),
            Path.Combine(game,"codex_auto_language.rpyc"),
            Path.Combine(game,"codex_dialogue_fix.rpyc")
        };
        foreach(string file in compiled)
        {
            try
            {
                if(!File.Exists(file)) continue;
                string stale=file+".stale_codex_"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
                File.Move(file,stale);
            }
            catch(Exception ex){ AddLog("旧编译缓存保留："+Path.GetFileName(file)+" / "+ex.Message); }
        }
    }

    HashSet<string> ReadRenPyStringKeys(string languageDir)
    {
        var result=new HashSet<string>(StringComparer.Ordinal);
        if(!Directory.Exists(languageDir)) return result;
        foreach(string file in Directory.GetFiles(languageDir,"*.rpy",SearchOption.AllDirectories))
        {
            if(Path.GetFileName(file).Equals("codex_strings.rpy",StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                foreach(string line in File.ReadLines(file,Encoding.UTF8))
                {
                    var m=Regex.Match(line,@"^\s*old\s+""((?:\\.|[^""])*)""");
                    if(m.Success) result.Add(UnescapeRenPy(m.Groups[1].Value));
                }
            }
            catch{}
        }
        return result;
    }

    string UnescapeRenPy(string value)
    {
        return (value??"").Replace("\\\"","\"").Replace("\\n","\n").Replace("\\\\","\\");
    }

    int WriteRenPyDialogueBlocks(string game,List<TextEntry> pairs)
    {
        string sourceLanguage=FindChineseDialogueLanguage(game);
        if(string.IsNullOrWhiteSpace(sourceLanguage))
        {
            AddLog("RenPy 对话块：未发现可复用的中文翻译模板，仅写入界面字符串。");
            return 0;
        }
        string sourceDir=Path.Combine(game,"tl",sourceLanguage);
        var translations=pairs.GroupBy(e=>e.Original)
            .ToDictionary(g=>g.Key,g=>SanitizeRenPyTranslation(g.Key,g.First().Translation),StringComparer.Ordinal);
        var blocks=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
        var scores=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in Directory.GetFiles(sourceDir,"*.rpy",SearchOption.AllDirectories))
        {
            try
            {
                string[] fileLines=File.ReadAllLines(file,Encoding.UTF8);
                for(int i=0;i<fileLines.Length;)
                {
                    var start=Regex.Match(fileLines[i],@"^\s*translate\s+\S+\s+([A-Za-z0-9_]+)\s*:");
                    if(!start.Success){ i++; continue; }
                    string id=start.Groups[1].Value;
                    int end=i+1;
                    while(end<fileLines.Length&&!Regex.IsMatch(fileLines[end],@"^\s*translate\s+\S+\s+\S+\s*:")) end++;
                    if(!id.Equals("strings",StringComparison.OrdinalIgnoreCase)&&
                       !id.Equals("python",StringComparison.OrdinalIgnoreCase))
                    {
                        var block=fileLines.Skip(i).Take(end-i).ToList();
                        block[0]=Regex.Replace(block[0],@"^(\s*translate\s+)\S+",m=>m.Groups[1].Value+"schinese");
                        ApplyTranslationsToDialogueBlock(block,translations);
                        int score=DialogueBlockScore(block);
                        int oldScore;
                        if(!scores.TryGetValue(id,out oldScore)||score>oldScore)
                        {
                            scores[id]=score;
                            blocks[id]=block;
                        }
                    }
                    i=end;
                }
            }
            catch(Exception ex){ AddLog("对话模板跳过："+ProjectScanner.Rel(game,file)+" / "+ex.Message); }
        }
        if(blocks.Count==0) return 0;
        string output=Path.Combine(game,"tl","schinese","codex_dialogues.rpy");
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        if(File.Exists(output)) File.Copy(output,output+".bak_codex_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),true);
        var lines=new List<string>{"# Dialogue blocks generated by 一键汉化 10.2 混合版.","# Source template: "+sourceLanguage,""};
        foreach(var block in blocks.OrderBy(k=>k.Key,StringComparer.Ordinal))
        {
            lines.AddRange(block.Value);
            lines.Add("");
        }
        File.WriteAllLines(output,lines,new UTF8Encoding(true));
        AddLog("RenPy 对话模板："+sourceLanguage+" -> schinese，"+blocks.Count+" 个去重对话块。");
        return blocks.Count;
    }

    string FindChineseDialogueLanguage(string game)
    {
        string tl=Path.Combine(game,"tl");
        if(!Directory.Exists(tl)) return "";
        string best=""; int bestScore=0;
        foreach(string dir in Directory.GetDirectories(tl))
        {
            string name=Path.GetFileName(dir);
            if(name.Equals("schinese",StringComparison.OrdinalIgnoreCase)) continue;
            if(!Regex.IsMatch(name,@"mandarin|chinese|zh|cn",RegexOptions.IgnoreCase)) continue;
            int score=0;
            foreach(string file in Directory.GetFiles(dir,"*.rpy",SearchOption.AllDirectories))
            {
                try
                {
                    string text=File.ReadAllText(file,Encoding.UTF8);
                    score+=Regex.Matches(text,@"(?m)^\s*translate\s+\S+\s+(?!strings\b|python\b)[A-Za-z0-9_]+\s*:").Count*5;
                    score+=Math.Min(5000,Regex.Matches(text,@"[\u3400-\u9fff]").Count);
                }
                catch{}
            }
            if(score>bestScore){ bestScore=score; best=name; }
        }
        return bestScore>=20?best:"";
    }

    void ApplyTranslationsToDialogueBlock(List<string> block,Dictionary<string,string> translations)
    {
        for(int i=0;i<block.Count;i++)
        {
            string trimmed=block[i].TrimStart();
            if(!trimmed.StartsWith("#",StringComparison.Ordinal)) continue;
            var quoted=Regex.Matches(block[i],@"""((?:\\.|[^""])*)""");
            if(quoted.Count==0) continue;
            string original=UnescapeRenPy(quoted[quoted.Count-1].Groups[1].Value);
            string translated;
            if(!translations.TryGetValue(original,out translated)||string.IsNullOrWhiteSpace(translated)) continue;
            for(int j=i+1;j<block.Count&&j<=i+8;j++)
            {
                string active=block[j].TrimStart();
                if(active.Length==0||active.StartsWith("#",StringComparison.Ordinal)) continue;
                if(active.StartsWith("voice ",StringComparison.Ordinal)||active.StartsWith("play ",StringComparison.Ordinal)) continue;
                var values=Regex.Matches(block[j],@"""((?:\\.|[^""])*)""");
                if(values.Count==0) break;
                var last=values[values.Count-1];
                block[j]=block[j].Substring(0,last.Index)+"\""+EscapeRenPy(translated)+"\""+block[j].Substring(last.Index+last.Length);
                break;
            }
        }
    }

    int DialogueBlockScore(List<string> block)
    {
        int chinese=0,activeQuoted=0,commented=0;
        foreach(string line in block)
        {
            string t=line.TrimStart();
            if(t.StartsWith("#",StringComparison.Ordinal)){ commented++; continue; }
            chinese+=Regex.Matches(line,@"[\u3400-\u9fff]").Count;
            if(Regex.IsMatch(line,@"""(?:\\.|[^""])*""")) activeQuoted++;
        }
        return chinese*20+activeQuoted*2-commented;
    }


    bool IsSafeTranslationPair(TextEntry e)
    {
        if(e==null || string.IsNullOrWhiteSpace(e.Original) || string.IsNullOrWhiteSpace(e.Translation)) return false;
        if(e.Original==e.Translation) return false;
        if(ProjectScanner.IsResourceLikeTextPublic(e.Original) || ProjectScanner.IsResourceLikeTextPublic(e.Translation)) return false;
        if((e.Original.IndexOf("/",StringComparison.Ordinal)>=0 || e.Original.IndexOf("\\",StringComparison.Ordinal)>=0) && (e.Original.EndsWith(".otf",StringComparison.OrdinalIgnoreCase) || e.Original.EndsWith(".ttf",StringComparison.OrdinalIgnoreCase))) return false;
        if((e.Translation.IndexOf("/",StringComparison.Ordinal)>=0 || e.Translation.IndexOf("\\",StringComparison.Ordinal)>=0) && (e.Translation.EndsWith(".otf",StringComparison.OrdinalIgnoreCase) || e.Translation.EndsWith(".ttf",StringComparison.OrdinalIgnoreCase))) return false;
        return true;
    }

    string SanitizeRenPyTranslation(string original,string translation)
    {
        string t=(translation??"").Replace("\u200b","").Replace("\u200c","").Replace("\u200d","");
        var oldFonts=Regex.Matches(original??"","\\{font=([^}]+)\\}");
        var newFonts=Regex.Matches(t,"\\{font=([^}]+)\\}");
        int n=Math.Min(oldFonts.Count,newFonts.Count);
        for(int i=0;i<n;i++) t=t.Replace(newFonts[i].Value,oldFonts[i].Value);
        return t;
    }

    void WriteRenPyFontFix(string game)
    {
        try
        {
            EnsureRenPyChineseFont(game);
            string font=Directory.GetFiles(game,"*",SearchOption.AllDirectories)
                .Where(f=>Regex.IsMatch(Path.GetFileName(f),@"^(codex_zh\.(ttc|ttf|otf)|NotoSansSC.*\.(ttf|otf))$",RegexOptions.IgnoreCase))
                .Select(f=>ProjectScanner.Rel(game,f).Replace('\\','/')).FirstOrDefault();
            if(string.IsNullOrWhiteSpace(font)) return;
            RepairRenPyExistingFontConfig(game,font);
            string fix=Path.Combine(game,"tl","schinese","codex_font_fix.rpy");
            Directory.CreateDirectory(Path.GetDirectoryName(fix));
            string body="translate schinese python:\r\n"+
                "    gui.text_font = \""+font+"\"\r\n"+
                "    gui.interface_text_font = \""+font+"\"\r\n"+
                "    gui.name_text_font = \""+font+"\"\r\n"+
                "    gui.button_text_font = gui.interface_text_font\r\n"+
                "    gui.choice_button_text_font = gui.text_font\r\n";
            File.WriteAllText(fix,body,new UTF8Encoding(true));
            string global=Path.Combine(game,"codex_dialogue_fix.rpy");
            string globalBody="# Chinese dialogue compatibility patch generated by 一键汉化 10.2 混合版.\r\n"+
                "init 999 python:\r\n"+
                "    try:\r\n"+
                "        gui.text_font = \""+font+"\"\r\n"+
                "        gui.interface_text_font = \""+font+"\"\r\n"+
                "        gui.name_text_font = \""+font+"\"\r\n"+
                "        style.default.font = \""+font+"\"\r\n"+
                "        style.say_label.font = \""+font+"\"\r\n"+
                "        style.say_dialogue.font = \""+font+"\"\r\n"+
                "        style.say_thought.font = \""+font+"\"\r\n"+
                "        style.history_name.font = \""+font+"\"\r\n"+
                "        style.history_text.font = \""+font+"\"\r\n"+
                "        style.choice_button_text.font = \""+font+"\"\r\n"+
                "        style.button_text.font = \""+font+"\"\r\n"+
                "    except Exception as error:\r\n"+
                "        renpy.log(\"Codex dialogue font repair skipped: %r\" % error)\r\n";
            File.WriteAllText(global,globalBody,new UTF8Encoding(true));
            AddLog("RenPy 中文字体已覆盖：姓名、对白、选项和历史记录。");
        }
        catch(Exception ex){ AddLog("RenPy字体修复跳过："+ex.Message); }
    }

    void EnsureRenPyChineseFont(string game)
    {
        bool exists=Directory.GetFiles(game,"*",SearchOption.AllDirectories)
            .Any(f=>Regex.IsMatch(Path.GetFileName(f),@"^(codex_zh\.(ttc|ttf|otf)|NotoSansSC.*\.(ttf|otf))$",RegexOptions.IgnoreCase));
        if(exists) return;
        string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string fonts=Path.Combine(windows,"Fonts");
        string source=new[]{"msyh.ttc","msyhbd.ttc","simhei.ttf","simsun.ttc","msjh.ttc"}
            .Select(name=>Path.Combine(fonts,name)).FirstOrDefault(File.Exists);
        if(string.IsNullOrWhiteSpace(source)) return;
        string targetDir=Path.Combine(game,"fonts");
        Directory.CreateDirectory(targetDir);
        string target=Path.Combine(targetDir,"codex_zh"+Path.GetExtension(source).ToLowerInvariant());
        File.Copy(source,target,true);
        AddLog("已为游戏补充中文字体："+ProjectScanner.Rel(game,target));
    }

    void RepairRenPyExistingFontConfig(string game,string font)
    {
        string[] rels={"tl\\None\\style.rpy","tl\\schinese\\style.rpy"};
        foreach(string rel in rels)
        {
            string f=Path.Combine(game,rel);
            if(!File.Exists(f)) continue;
            string text=File.ReadAllText(f,Encoding.UTF8);
            string patched=Regex.Replace(text,"gui\\.text_font\\s*=\\s*\"[^\"]+\"","gui.text_font = \""+font+"\"");
            patched=Regex.Replace(patched,"gui\\.interface_text_font\\s*=\\s*\"[^\"]+\"","gui.interface_text_font = \""+font+"\"");
            patched=patched.Replace("gui.name_text_font = \"字体/ethnocentric rg.otf\"","gui.name_text_font = \"font/ethnocentric rg.otf\"");
            if(patched!=text)
            {
                File.Copy(f,f+".bak_codex_font_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),true);
                File.WriteAllText(f,patched,new UTF8Encoding(true));
                AddLog("RenPy字体配置已修复："+ProjectScanner.Rel(game,f));
            }
        }
    }

    List<List<string>> BuildTranslationBatches(List<string> source,int maxItems,int maxChars)
    {
        var result=new List<List<string>>();
        foreach(var languageGroup in source.GroupBy(s=>Regex.IsMatch(s??"","[\u3040-\u30ff\u31f0-\u31ff]")?"ja":"latin"))
        {
            var batch=new List<string>(); int chars=0;
            foreach(string text in languageGroup)
            {
                if(batch.Count>0&&(batch.Count>=maxItems||chars+text.Length>maxChars)){ result.Add(batch); batch=new List<string>(); chars=0; }
                batch.Add(text); chars+=text.Length+14;
            }
            if(batch.Count>0) result.Add(batch);
        }
        return result;
    }

    bool GoogleAvailable()
    {
        lock(providerSync) return DateTime.UtcNow>=googleBlockedUntil;
    }

    void BlockGoogle(Exception ex)
    {
        lock(providerSync)
        {
            googleBlockedUntil=DateTime.UtcNow.AddSeconds(90);
            lastProviderError="Google 暂停 90 秒："+ex.Message;
        }
    }

    string MyMemoryTranslate(string text)
    {
        if(string.IsNullOrWhiteSpace(text)) return "";
        byte[] bytes=Encoding.UTF8.GetBytes(text);
        if(bytes.Length>480) return "";
        string source=Regex.IsMatch(text,"[\u3040-\u30ff\u31f0-\u31ff]")?"ja":
            Regex.IsMatch(text,"[\u0400-\u04ff]")?"ru":
            Regex.IsMatch(text,"[\uac00-\ud7af]")?"ko":"en";
        string url="https://api.mymemory.translated.net/get?q="+Uri.EscapeDataString(text)
            +"&langpair="+source+"%7Czh-CN&mt=1";
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.Timeout=15000; req.ReadWriteTimeout=15000; req.UserAgent="Mozilla/5.0";
        using(var resp=(HttpWebResponse)req.GetResponse())
        using(var sr=new StreamReader(resp.GetResponseStream(),Encoding.UTF8))
        {
            var ser=new JavaScriptSerializer();
            var root=ser.DeserializeObject(sr.ReadToEnd()) as Dictionary<string,object>;
            object responseData;
            if(root!=null&&root.TryGetValue("responseData",out responseData))
            {
                var data=responseData as Dictionary<string,object>;
                object translated;
                if(data!=null&&data.TryGetValue("translatedText",out translated)&&translated!=null)
                {
                    string value=translated.ToString().Trim();
                    if(value.Length>0&&!value.Equals(text,StringComparison.Ordinal))
                    {
                        System.Threading.Interlocked.Increment(ref memoryProviderSuccess);
                        return value;
                    }
                }
            }
        }
        return "";
    }

    string TranslateSingleMulti(string text)
    {
        if(GoogleAvailable())
        {
            try
            {
                string value=GoogleTranslate(text);
                if(!string.IsNullOrWhiteSpace(value)&&value!=text)
                {
                    System.Threading.Interlocked.Increment(ref googleProviderSuccess);
                    return value;
                }
            }
            catch(Exception ex){ BlockGoogle(ex); }
        }
        try{ return MyMemoryTranslate(text); }
        catch(Exception ex){ lock(providerSync) lastProviderError="MyMemory："+ex.Message; return ""; }
    }

    Dictionary<string,string> MultiProviderTranslateBatch(List<string> batch)
    {
        var result=new Dictionary<string,string>();
        if(batch.Count==1){ string one=TranslateSingleMulti(batch[0]); if(!string.IsNullOrWhiteSpace(one)) result[batch[0]]=one; return result; }
        var joined=new StringBuilder();
        for(int i=0;i<batch.Count;i++) joined.Append("[[CX").Append(i.ToString("D3")).Append("]] ").Append(batch[i]).Append("\n");
        string translated="";
        if(GoogleAvailable())
        {
            try{ translated=GoogleTranslate(joined.ToString()); }
            catch(Exception ex){ BlockGoogle(ex); }
        }
        var matches=Regex.Matches(translated??"",@"\[\[\s*CX\s*(\d{3})\s*\]\]");
        for(int i=0;i<matches.Count;i++)
        {
            int index; if(!int.TryParse(matches[i].Groups[1].Value,out index)||index<0||index>=batch.Count) continue;
            int start=matches[i].Index+matches[i].Length;
            int end=i+1<matches.Count?matches[i+1].Index:translated.Length;
            string value=translated.Substring(start,end-start).Trim();
            if(value.Length>0)
            {
                result[batch[index]]=value;
                System.Threading.Interlocked.Increment(ref googleProviderSuccess);
            }
        }
        if(result.Count<batch.Count)
        {
            foreach(string source in batch.Where(s=>!result.ContainsKey(s)))
            {
                string value=TranslateSingleMulti(source);
                if(!string.IsNullOrWhiteSpace(value)) result[source]=value;
            }
        }
        return result;
    }

    int PatchRenPySourceFiles(List<TextEntry> pairs)
    {
        int changed=0;
        var byFile=pairs.Where(e=>!string.IsNullOrWhiteSpace(e.File) && e.File.EndsWith(".rpy",StringComparison.OrdinalIgnoreCase))
            .GroupBy(e=>e.File).ToList();
        foreach(var g in byFile)
        {
            try
            {
                string rel=g.Key.Replace('/','\\');
                if(ProjectScanner.SkipRenPyPath(rel) || IsUnsafeRenPyPatchPath(rel)) { AddLog("RenPy脚本写回跳过运行脚本："+g.Key); continue; }
                string marker="codex_unpacked_cache\\";
                int idx=rel.IndexOf(marker,StringComparison.OrdinalIgnoreCase);
                if(idx<0) continue;
                string sub=rel.Substring(idx+marker.Length);
                if(IsUnsafeRenPyPatchPath(sub)) { AddLog("RenPy脚本写回跳过运行脚本："+sub); continue; }
                string src=Path.Combine(Root,g.Key);
                string target=Path.Combine(Root,"game",sub);
                if(!File.Exists(src)) continue;
                string text=File.ReadAllText(src,Encoding.UTF8);
                string patched=text;
                int local=0;
                foreach(var e in g)
                {
                    if(string.IsNullOrWhiteSpace(e.Translation) || e.Original==e.Translation) continue;
                    string oldEsc=EscapeRenPy(e.Original);
                    string newEsc=EscapeRenPy(SanitizeRenPyTranslation(e.Original,e.Translation));
                    string before=patched;
                    patched=patched.Replace("\""+oldEsc+"\"","\""+newEsc+"\"");
                    if(before==patched && e.Original.Length>=3) patched=patched.Replace(e.Original,e.Translation);
                    if(before!=patched) local++;
                }
                if(local>0 && patched!=text)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if(File.Exists(target)) File.Copy(target,target+".bak_codex_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),true);
                    File.WriteAllText(target,patched,new UTF8Encoding(true));
                    changed+=local;
                    AddLog("RenPy脚本写回："+ProjectScanner.Rel(Root,target)+" / "+local+" 处");
                }
            }
            catch(Exception ex){ AddLog("RenPy脚本写回跳过："+g.Key+" / "+ex.Message); }
        }
        return changed;
    }

    bool IsUnsafeRenPyPatchPath(string rel)
    {
        string p=(rel??"").Replace('/','\\').ToLowerInvariant();
        // Existing Ren'Py language packs register the same old/new keys. Writing
        // translated loose scripts into them creates duplicate-translation errors.
        if(p.StartsWith("tl\\")||p.Contains("\\tl\\")) return true;
        if(p.Contains("\\custom_transitions\\")||p.Contains("\\shader")||p.Contains("\\shaders\\")||p.Contains("\\python-packages\\")) return true;
        if(p.Contains("\\gui\\")||p.Contains("\\images\\")||p.Contains("\\audio\\")||p.Contains("\\font\\")||p.Contains("\\cache\\")||p.Contains("\\saves\\")) return true;
        string n=Path.GetFileName(p);
        if(n.Contains("shader")||n.Contains("transition")||n.Contains("screen")||n.Contains("options")||n=="menu.rpy"||n=="screens.rpy"||n=="gui.rpy"||n=="options.rpy"||n=="language.rpy"||n=="help.rpy"||n=="profilemenu.rpy"||n=="zemaxsave.rpy") return true;
        return false;
    }

    string EscapeRenPy(string s){ return (s??"").Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r","\\n").Replace("\n","\\n"); }

    void ExportTsv()
    {
        if(!Directory.Exists(Root)){ MessageBox.Show(this,"请先选择游戏目录。 "); return; }
        var source = reviewFilterOnly ? allEntries.Where(e => !string.IsNullOrWhiteSpace(e.ReviewNote)).ToList() : allEntries;
        string fileName = reviewFilterOnly ? "codex_review_queue.tsv" : "codex_translate.tsv";
        string outp=Path.Combine(Root, fileName);
        var lines=new List<string>(); lines.Add("原文\t译文\t文件\t位置\t说话人\t校对提示\t出现次数\t前后文");
        foreach(var e in source)
            lines.Add(EscapeTsv(e.Original)+"\t"+EscapeTsv(e.Translation)+"\t"+EscapeTsv(e.File)+"\t"+EscapeTsv(e.AllLocations ?? e.Path)+"\t"+EscapeTsv(e.Speaker)+"\t"+EscapeTsv(e.ReviewNote)+"\t"+Math.Max(1,e.OccurrenceCount)+"\t"+EscapeTsv(e.Context));
        File.WriteAllLines(outp,lines.ToArray(),new UTF8Encoding(false));
        ExportLunaRengongJson(Root, dict);
        AddLog("已导出：" + fileName + "（" + source.Count + " 条）及 LunaTranslator 本地词典 Hanhua10-Luna.json。");
    }
    string EscapeTsv(string s){ return (s??"").Replace("\r"," ").Replace("\n"," ").Replace("\t"," "); }

    void UninstallTranslation()
    {
        if(translationRunning||scanRunning)return;
        if(Unity10.Is(Root)){if(MessageBox.Show(this,"停用并备份整个 BepInEx 目录和加载器？","XUnity",MessageBoxButtons.YesNo)==DialogResult.Yes)UnityAction(true);return;}
        if(!Directory.Exists(Root)){ MessageBox.Show(this,"请先选择游戏目录。 "); return; }
        if(MessageBox.Show(this,"还原已跟踪的 JSON 和 RPG Maker 菜单并停用翻译补丁。保留缓存，旧版无校验记录的 JSON 不自动还原。继续？","卸载翻译",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes) return;
        int n=0;
        try
        {
            if(IsRenPy()) n+=UninstallRenPyTranslation();
            else {
                n+=RpgText.Uninstall(Root);
                if(n>0){scannedRoot="";allEntries.Clear();BindPreview(new List<TextEntry>());}
            }
            n+=UninstallRuntimeFiles();
            AddLog("卸载翻译完成：已还原或停用 "+n+" 个工具文件。缓存字典保留。 ");
            MessageBox.Show(this,"卸载完成：已还原或停用 "+n+" 个工具文件。\r\nAutoTranslatorDict.json 缓存已保留。 ");
        }
        catch(Exception ex){ MessageBox.Show(this,"卸载失败："+ex.Message); }
    }

    int UninstallRuntimeFiles()
    {
        int n=0;
        string[] rels={"www\\js\\plugins\\CodexLiveTranslator.js","www\\AutoTranslatorDict.json","js\\plugins\\CodexLiveTranslator.js"};
        foreach(var r in rels)
        {
            string f=Path.Combine(Root,r);
            if(File.Exists(f)) { SafeDisableFile(f); n++; }
        }
        return n;
    }

    int UninstallRenPyTranslation()
    {
        int n=0;
        string game=Path.Combine(Root,"game");
        string[] files={
            Path.Combine(game,"tl","schinese","codex_strings.rpy"),
            Path.Combine(game,"tl","schinese","codex_strings.rpyc"),
            Path.Combine(game,"tl","schinese","codex_dialogues.rpy"),
            Path.Combine(game,"tl","schinese","codex_dialogues.rpyc"),
            Path.Combine(game,"tl","schinese","codex_font_fix.rpy"),
            Path.Combine(game,"tl","schinese","codex_font_fix.rpyc"),
            Path.Combine(game,"codex_dialogue_fix.rpy"),
            Path.Combine(game,"codex_dialogue_fix.rpyc"),
            Path.Combine(game,"codex_auto_language.rpy"),
            Path.Combine(game,"codex_auto_language.rpyc")
        };
        foreach(var f in files) if(File.Exists(f)){ SafeDisableFile(f); n++; }
        string unsafeDir=Path.Combine(game,"custom_transitions");
        string cacheDir=Path.Combine(Root,"codex_unpacked_cache","custom_transitions");
        if(Directory.Exists(unsafeDir) && Directory.Exists(cacheDir))
        {
            foreach(var f in Directory.GetFiles(unsafeDir,"*.rpy*",SearchOption.TopDirectoryOnly))
            {
                string name=Path.GetFileNameWithoutExtension(f);
                if(File.Exists(Path.Combine(cacheDir,name+".rpy")) || File.Exists(Path.Combine(cacheDir,name+".rpyc"))) { SafeDisableFile(f); n++; }
            }
        }
        return n;
    }

    void SafeDisableFile(string f)
    {
        if(!File.Exists(f)) return;
        string dst=f+".disabled_codex_"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
        File.Move(f,dst);
        AddLog("已禁用："+ProjectScanner.Rel(Root,f));
    }

    void WriteBack()
    {
        int unsafeCount=allEntries.Count(e=>!string.IsNullOrWhiteSpace(e.Translation)&&!PlaceholderProtector.Valid(e.Original,e.Translation));
        if(unsafeCount>0){MessageBox.Show(this,"发现 "+unsafeCount+" 条控制符异常，已暂停写回。请先查漏与补翻。");return;}
        if(!string.IsNullOrEmpty(selectedDocFile) && File.Exists(selectedDocFile))
        {
            foreach(var e in allEntries){ if(!string.IsNullOrWhiteSpace(e.Translation)) dict[e.Original]=e.Translation; }
            int replaced;
            string outFile = DocTranslator.WriteTranslatedDocument(selectedDocFile, dict, out replaced);
            SaveDict();
            RecordCurrentProject();
            AddLog("生肉文本/字幕导出完成：" + Path.GetFileName(outFile) + "（替换 " + replaced + " 行，原文件已完整保留）。");
            SetStats(Path.GetFileName(selectedDocFile), "已导出成品", "替换 " + replaced + " 行");
            MessageBox.Show(this, "翻译成品已生成（原文件未改动）：\r\n" + outFile + "\r\n共替换 " + replaced + " 行。", "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if(Unity10.Is(Root)){Hybrid(false);return;}
        if(!Directory.Exists(Root)){ MessageBox.Show(this,"请先选择游戏目录。 "); return; }
        lastRenPyDialogueBlocks=0; lastRenPyLanguageReady=false; lastRenPyFontReady=false; lastRenPyVerification="";
        foreach(var e in allEntries){ if(!string.IsNullOrWhiteSpace(e.Translation)) dict[e.Original]=e.Translation; }
        SaveDict();
        int changed=0;
        if(IsSrpg()) changed+=PatchSrpgSafe();
        try{if(IsRenPy()) { changed+=WriteBackRenPy(); changed+=WriteBackKagFiles(); } else { changed+=WriteBackJsonFiles(); changed+=RpgJsPluginUtil.WriteBackAll(Root, allEntries, dict, AddLog); changed+=WriteBackKagFiles(); changed+=WriteBackBinaryFiles(); }}
        catch(Exception ex){AddLog("写回停止："+ex.Message);MessageBox.Show(this,ex.Message,"写回停止");return;}
        AddLog("写回完成："+changed+" 处。 ");
        string verify=IsRenPy()?lastRenPyVerification:"文件写回已完成";
        bool renpyReady=!IsRenPy()||(lastRenPyLanguageReady&&lastRenPyFontReady);
        SetStats(Path.GetFileName(Root),renpyReady?"一键汉化完成":"写回需要检查",verify);
        state.Text=(renpyReady?"一键汉化完成：":"写回需要检查：")+verify+"。";
        string message="写回完成："+changed+" 处。\r\n"+verify+
            "\r\n已自动保存 AutoTranslatorDict.json。"+
            (IsRenPy()?"\r\n请完整退出并重新启动游戏，使新的语言文件生效。":"");
        MessageBox.Show(this,message);
    }
    static void WriteJsonAtomic(string path, Dictionary<string, string> data)
    {
        var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        string json = ser.Serialize(data);
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);
    }
    void SaveDict(){ SaveDictSnapshot(new Dictionary<string,string>(dict, StringComparer.Ordinal)); }
    void SaveDictSnapshot(Dictionary<string,string> snapshot)
    {
        if(Unity10.Is(Root)){AddLog("Unity 译文仅保留在项目中，点击写回游戏生成词典。");return;}
        // P0-04: Isolate project dictionary from global cache — never dump full snapshot when project has no scanned entries
        if(allEntries.Count == 0 && manualEditedKeys.Count == 0) return;
        var owned = new HashSet<string>(allEntries.Where(e => e != null && !string.IsNullOrWhiteSpace(e.Original)).Select(e => e.Original), StringComparer.Ordinal);
        foreach(string mk in manualEditedKeys) owned.Add(mk);
        var projectOnly = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach(var kv in snapshot) if(owned.Contains(kv.Key)) projectOnly[kv.Key] = kv.Value;
        if(Directory.Exists(Root)) WriteJsonAtomic(Path.Combine(Root,"AutoTranslatorDict.json"), projectOnly);
    }


    int WriteBackBinaryFiles()
    {
        int total=0;
        var groups=allEntries.Where(e=>!string.IsNullOrWhiteSpace(e.Translation) && !string.IsNullOrWhiteSpace(e.Path) && e.Path.StartsWith("bin-"))
            .GroupBy(e=>e.File).ToList();
        foreach(var g in groups)
        {
            string file=Path.Combine(Root,g.Key);
            if(!File.Exists(file)) continue;
            try
            {
                byte[] data=File.ReadAllBytes(file);
                int local=0, skipped=0;
                foreach(var e in g)
                {
                    var parts=e.Path.Split('/');
                    if(parts.Length<3) continue;
                    int off,len;
                    if(!int.TryParse(parts[1],out off) || !int.TryParse(parts[2],out len)) continue;
                    if(off<0 || len<=0 || off+len>data.Length) continue;
                    byte[] repl=null;
                    if(parts[0]=="bin-sjis") repl=Encoding.GetEncoding(932).GetBytes(e.Translation);
                    else if(parts[0]=="bin-u16le") repl=Encoding.Unicode.GetBytes(e.Translation);
                    else if(parts[0]=="bin-u16be") repl=Encoding.BigEndianUnicode.GetBytes(e.Translation);
                    if(repl==null) continue;
                    if(repl.Length>len){ skipped++; continue; }
                    Array.Clear(data,off,len);
                    Array.Copy(repl,0,data,off,repl.Length);
                    local++;
                }
                if(local>0)
                {
                    File.Copy(file,file+".bak_codex_bin_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),true);
                    File.WriteAllBytes(file,data);
                    AddLog("二进制安全写回："+g.Key+" / "+local+" 处，过长跳过 "+skipped);
                    total+=local;
                }
            }
            catch(Exception ex){ AddLog("二进制写回跳过："+g.Key+" / "+ex.Message); }
        }
        return total;
    }


    internal static Encoding DetectScriptEncoding(string path, out string lineEnding)
    {
        lineEnding = "\r\n";
        try
        {
            byte[] buf = File.ReadAllBytes(path);
            Encoding enc;
            if (buf.Length >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) enc = new UTF8Encoding(true);
            else if (buf.Length >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) enc = Encoding.Unicode;
            else if (buf.Length >= 2 && buf[0] == 0xFE && buf[1] == 0xFF) enc = Encoding.BigEndianUnicode;
            else
            {
                try { new UTF8Encoding(false, true).GetString(buf); enc = new UTF8Encoding(false); }
                catch { enc = Encoding.GetEncoding(932); }
            }
            string sample = enc.GetString(buf, 0, Math.Min(buf.Length, 8192));
            if (!sample.Contains("\r\n") && sample.Contains("\n")) lineEnding = "\n";
            return enc;
        }
        catch { return new UTF8Encoding(false); }
    }

    internal static int WriteBackKagFileSafe(string fullPath, IEnumerable<TextEntry> fileEntries, Dictionary<string, string> map)
    {
        if (!File.Exists(fullPath)) return 0;
        string eol;
        Encoding enc = DetectScriptEncoding(fullPath, out eol);
        string rawAll = File.ReadAllText(fullPath, enc);
        bool trailingNewline = rawAll.EndsWith("\n");
        string[] lines = rawAll.Replace("\r\n", "\n").Split('\n');
        var byLine = new Dictionary<int, string>();
        foreach (var e in fileEntries)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Path) || !e.Path.StartsWith("line/", StringComparison.Ordinal)) continue;
            int idx;
            if (int.TryParse(e.Path.Substring(5), out idx) && idx >= 0 && idx < lines.Length)
                byLine[idx] = e.Original;
        }
        int local = 0;
        foreach (var kv in byLine)
        {
            int i = kv.Key;
            string expectedOrig = kv.Value;
            string raw = lines[i];
            string trimmed = raw.Trim();
            if (!string.Equals(trimmed, expectedOrig, StringComparison.Ordinal)) continue; // line changed since scan -> skip safely
            string tr;
            if (!map.TryGetValue(expectedOrig, out tr) || string.IsNullOrWhiteSpace(tr) || tr == expectedOrig) continue;
            if (!PlaceholderProtector.Valid(expectedOrig, tr)) continue; // protect [r]/[p]/[l] inline KAG control tags!
            int lead = raw.Length - raw.TrimStart().Length;
            lines[i] = raw.Substring(0, lead) + tr.Replace("\r", "").Replace("\n", "");
            local++;
        }
        if (local > 0)
        {
            string bak = fullPath + ".bak_hanhua_ks_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            File.Copy(fullPath, bak, false);
            string joined = string.Join(eol, lines);
            if (!trailingNewline && joined.EndsWith(eol)) joined = joined.Substring(0, joined.Length - eol.Length);
            // P0: If original encoding (e.g. Shift-JIS 932) cannot losslessly represent Simplified Chinese, upgrade to UTF-8 BOM instead of silently writing '?'
            Encoding outEnc = enc;
            if (enc.CodePage != 65001 && enc.CodePage != 1200 && enc.CodePage != 1201)
            {
                try
                {
                    var strictEnc = Encoding.GetEncoding(enc.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                    strictEnc.GetBytes(joined);
                }
                catch { outEnc = new UTF8Encoding(true); }
            }
            string tmp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, joined, outEnc);
            File.Replace(tmp, fullPath, null);
        }
        return local;
    }

    int WriteBackKagFiles()
    {
        var groups = allEntries.Where(e => e.Kind == "kag-ks" && !string.IsNullOrWhiteSpace(e.Translation) && !string.IsNullOrWhiteSpace(e.File))
            .GroupBy(e => e.File, StringComparer.OrdinalIgnoreCase).ToList();
        int total = 0;
        foreach (var g in groups)
        {
            string full = Path.Combine(Root, g.Key);
            try
            {
                int local = WriteBackKagFileSafe(full, g, dict);
                if (local > 0) { AddLog("KAG 剧本写回：" + g.Key + " / " + local + " 处"); total += local; }
            }
            catch (Exception ex) { AddLog("KAG 剧本写回跳过：" + g.Key + " / " + ex.Message); }
        }
        return total;
    }

    int WriteBackJsonFiles()
    {
        var files=allEntries.Where(e=>e.File.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
            .Select(e=>Path.Combine(Root,e.File)).Distinct().Where(File.Exists)
            .Where(f=>!ProjectScanner.IsDictionaryLikeFile(f)).ToList();
        return JsonWriteBackUtil.WriteBackJsonFiles(Root,files,dict,AddLog);
    }
    int PatchSrpgSafe()
    {
        string dts=Path.Combine(Root,"data.dts"); if(!File.Exists(dts)) return 0;
        try{ byte[] data=File.ReadAllBytes(dts); int matched, skipped; int rep=PatchQuotedUtf16(data,dict,out matched,out skipped); if(rep>0){ File.Copy(dts,dts+".bak_codex_safe_"+DateTime.Now.ToString("yyyyMMdd_HHmmss"),true); File.WriteAllBytes(dts,data); AddLog("SRPG安全写回："+rep+"，过长跳过 "+skipped); } else AddLog("SRPG安全写回 0 命中，转运行时。 "); return rep; } catch(Exception ex){ AddLog("SRPG写回失败："+ex.Message); return 0; }
    }
    static int PatchQuotedUtf16(byte[] data, Dictionary<string,string> map, out int matched, out int skippedLong)
    {
        matched=0; skippedLong=0; int replacements=0; var enc=Encoding.Unicode;
        for(int i=0;i+3<data.Length;i+=2){ bool quote=(data[i]==0x27||data[i]==0x22)&&data[i+1]==0; if(!quote) continue; byte q=data[i]; int start=i+2,end=start; while(end+1<data.Length && !(data[end]==q && data[end+1]==0)) end+=2; if(end+1>=data.Length) break; int len=end-start; if(len>0 && len<4096){ string o=enc.GetString(data,start,len); string t; if(map.TryGetValue(o,out t)&&!string.IsNullOrWhiteSpace(t)){ if(t.Length<=o.Length){ byte[] b=enc.GetBytes(t+new string(' ',o.Length-t.Length)); Array.Copy(b,0,data,start,b.Length); replacements++; matched++; } else skippedLong++; } } i=end; }
        return replacements;
    }

    void StartNormalRuntimeBridge(){ srpgHookMode=false; StartRuntimeBridge(); }
    void StartSrpgHook(){ srpgHookMode=true; AddLog("SRPGHook 启动：后台 OCR + 缓存 + 悬浮译文。 "); StartRuntimeBridge(); }
    void StartRuntimeBridge()
    {
        if(runtimeOn){ ocrRequestSeq++; runtimeTimer.Stop(); runtimeOn=false; if(overlay!=null&&!overlay.IsDisposed) overlay.Hide(); UpdateStopButton(); AddLog("运行时挂载已停止。 "); return; }
        if(dict.Count==0) LoadDictQuiet(); runtimeCache.Clear(); lastFrameHash=0; lastOcrRaw="";
        AddLog("3秒后绑定当前前台游戏窗口，请点一下游戏窗口。 "); var t=new Timer(); int left=3; t.Interval=1000; t.Tick+=delegate{ left--; if(!translationRunning) state.Text="准备绑定游戏窗口："+left; if(left<=0){ t.Stop(); boundWindow=GetForegroundWindow(); if(boundWindow==IntPtr.Zero){ AddLog("绑定失败。 "); return; } runtimeOn=true; UpdateStopButton(); runtimeTimer.Interval=srpgHookMode?1800:2600; runtimeTimer.Tick-=RuntimeTick; runtimeTimer.Tick+=RuntimeTick; runtimeTimer.Start(); AddLog(srpgHookMode?"SRPGHook 已绑定。":"运行时挂载已绑定。"); RuntimeTick(null,null); } }; t.Start();
    }
    void RuntimeTick(object sender, EventArgs e)
    {
        if(!runtimeOn||boundWindow==IntPtr.Zero) return; if(runtimeBusy){ if(!translationRunning) state.Text="后台 OCR 处理中，跳过本轮。"; return; }
        string png; try{ png=CaptureWindowImage(boundWindow); if(png=="__NO_FRAME_CHANGE__"){ if(!translationRunning) state.Text="画面未变化，跳过 OCR。"; return; } if(string.IsNullOrWhiteSpace(png)) return; } catch(Exception ex){ AddLog("截图提示："+ex.Message); return; }
        runtimeBusy=true; System.Threading.ThreadPool.QueueUserWorkItem(delegate{ string text=""; string err=null; try{text=RunPowerShellOcr(png).Trim();}catch(Exception ex){err=ex.Message;} try{BeginInvoke((Action)(delegate{runtimeBusy=false; ProcessRuntimeText(text,err);}));}catch{runtimeBusy=false;} });
    }
    void ProcessRuntimeText(string text,string err)
    {
        if(!runtimeOn) return;
        if(!string.IsNullOrWhiteSpace(err)){ AddLog("OCR提示："+err); return; }
        if(string.IsNullOrWhiteSpace(text)){ if(!translationRunning) state.Text="暂未识别到文本"; return; }
        text=CleanOcrText(text);
        if(string.IsNullOrWhiteSpace(text)){ if(!translationRunning) state.Text="只识别到代码、路径或界面噪声，已过滤。"; return; }
        if(LooksAlreadyChinese(text)){ if(!translationRunning) state.Text="识别到内容已是中文，跳过。"; return; }
        if(text==lastOcrRaw){ if(!translationRunning) state.Text="文本未变化"; return; }
        lastOcrRaw=text;

        string translated;
        if(!runtimeCache.TryGetValue(text,out translated) || string.IsNullOrWhiteSpace(translated))
        {
            translated=MatchDictionaryLines(text);
            if(!string.IsNullOrWhiteSpace(translated)) runtimeCache[text]=translated;
        }

        if(!string.IsNullOrWhiteSpace(translated))
        {
            liveBox.Text="【抓取】\r\n"+text+"\r\n\r\n【译文（本地词典/缓存）】\r\n"+translated;
            RECT rr; if(GetWindowRect(boundWindow,out rr)) UpdateOverlay(rr,text,translated);
            AddLog("抓到新文本，已秒出本地译文。");
            return;
        }

        // Dictionary missed -> live Dual-API AI translation in background without freezing UI
        liveBox.Text="【抓取】\r\n"+text+"\r\n\r\n【译文】\r\n正在通过 AI 实时翻译...";
        RECT r0; if(GetWindowRect(boundWindow,out r0)) UpdateOverlay(r0,text,"正在 AI 实时翻译...");
        TranslateOcrTextAsync(text, true);
    }
    void TranslateOcrTextAsync(string text, bool updateOverlayWindow)
    {
        int mySeq = ++ocrRequestSeq;
        var cfgSnap = translatorCfg;
        var glossarySnap = (cfgSnap.AutoUseGlossary && Directory.Exists(Root)) ? GlossaryStore.Load(Root) : null;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            string tr = "", ch = "", err = null;
            try { tr = Translator10.TranslateSingleLineLive(text, cfgSnap, glossarySnap, out ch); }
            catch(Exception ex) { err = ex.Message; }
            try
            {
                BeginInvoke((Action)delegate
                {
                    if(!string.IsNullOrWhiteSpace(tr)) runtimeCache[text] = tr;
                    if(mySeq != ocrRequestSeq) return; // P1: ignore stale out-of-order or post-stop OCR response
                    if(!string.IsNullOrWhiteSpace(tr))
                    {
                        liveBox.Text = "【OCR 抓取】\r\n" + text + "\r\n\r\n【AI 译文（" + ch + "）】\r\n" + tr;
                        if(updateOverlayWindow && runtimeOn && boundWindow != IntPtr.Zero)
                        {
                            RECT rr; if(GetWindowRect(boundWindow, out rr)) UpdateOverlay(rr, text, tr);
                        }
                        AddLog("OCR 实时 AI 翻译完成（" + ch + "）。");
                    }
                    else
                    {
                        string msg = string.IsNullOrWhiteSpace(err) ? "未返回译文" : ("AI 翻译失败：" + err);
                        liveBox.Text = "【OCR 抓取】\r\n" + text + "\r\n\r\n【译文】\r\n" + msg;
                        if(updateOverlayWindow && runtimeOn && boundWindow != IntPtr.Zero)
                        {
                            RECT rr; if(GetWindowRect(boundWindow, out rr)) UpdateOverlay(rr, text, msg);
                        }
                        AddLog("OCR " + msg);
                    }
                });
            }
            catch { }
        });
    }
    void UpdateOverlay(RECT r,string raw,string translated){ if(overlay==null||overlay.IsDisposed) overlay=new OverlayForm(); int gameW=Math.Max(420,r.Right-r.Left); int ow=Math.Min(760,Math.Max(430,gameW-160)); int oh=138; int ox=r.Left+Math.Max(20,(gameW-ow)/2); int oy=Math.Max(r.Top+40,r.Bottom-oh-55); overlay.SetBounds(ox,oy,ow,oh); overlay.SetText(raw,translated); if(!overlay.Visible) overlay.Show(); overlay.TopMost=true; }
    string CaptureWindowImage(IntPtr h){ RECT r; if(h==IntPtr.Zero||!GetWindowRect(h,out r)) return ""; int w=r.Right-r.Left,hh=r.Bottom-r.Top; if(w<100||hh<100) return ""; int mx=Math.Max(0,w/20); int sy=srpgHookMode?r.Top+(hh*48/100):r.Top; int sh=srpgHookMode?Math.Max(160,hh*47/100):hh; if(sy+sh>r.Bottom) sh=r.Bottom-sy; Rectangle src=srpgHookMode?new Rectangle(r.Left+mx,sy,Math.Max(160,w-mx*2),Math.Max(120,sh)):new Rectangle(r.Left,r.Top,w,hh); string png=Path.Combine(Path.GetTempPath(),srpgHookMode?"codex_srpg_hook_ocr.png":"codex_game_runtime_ocr.png"); bool ov=overlay!=null&&!overlay.IsDisposed&&overlay.Visible; if(ov){overlay.Hide();Application.DoEvents();System.Threading.Thread.Sleep(45);} using(Bitmap bmp=new Bitmap(src.Width,src.Height)){ using(Graphics g=Graphics.FromImage(bmp)){g.CopyFromScreen(src.Left,src.Top,0,0,new Size(src.Width,src.Height));} if(srpgHookMode){ulong hash=QuickBitmapHash(bmp); if(hash==lastFrameHash){ if(ov) overlay.Show(); return "__NO_FRAME_CHANGE__";} lastFrameHash=hash;} bmp.Save(png,ImageFormat.Png);} if(ov) overlay.Show(); return png; }
    void OcrCurrentGame(){ AddLog("3秒后抓取当前前台窗口，请点一下游戏窗口。 "); var t=new Timer(); int left=3; t.Interval=1000; t.Tick+=delegate{left--; if(left<=0){t.Stop(); DoOcr();}}; t.Start(); }
    void DoOcr()
    {
        try
        {
            IntPtr h=GetForegroundWindow();
            string png=CaptureManualImage(h);
            string text=CleanOcrText(RunPowerShellOcr(png));
            if(string.IsNullOrWhiteSpace(text))
            {
                liveBox.Text="没有发现可翻译文本。\r\n代码、路径、堆栈和超长噪声已自动过滤。";
                AddLog("OCR完成：没有保留可翻译文本。 ");
                return;
            }
            string tr;
            if(!runtimeCache.TryGetValue(text, out tr) || string.IsNullOrWhiteSpace(tr))
                tr = MatchDictionaryLines(text);
            if(!string.IsNullOrWhiteSpace(tr))
            {
                runtimeCache[text] = tr;
                liveBox.Text="【OCR（已过滤噪声）】\r\n"+text+"\r\n\r\n【译文（本地词典/缓存）】\r\n"+tr;
                AddLog("OCR完成，已命中本地译文。");
                return;
            }
            liveBox.Text="【OCR（已过滤噪声）】\r\n"+text+"\r\n\r\n【译文】\r\n未命中本地词典，正在通过 AI 翻译...";
            AddLog("OCR完成，正在调用 AI 翻译...");
            TranslateOcrTextAsync(text, false);
        }
        catch(Exception ex){ MessageBox.Show(this,"OCR失败："+ex.Message); }
    }
    string CaptureManualImage(IntPtr h){ RECT r; if(h==IntPtr.Zero||!GetWindowRect(h,out r)) throw new Exception("没有抓到窗口"); int w=r.Right-r.Left,hh=r.Bottom-r.Top; string png=Path.Combine(Path.GetTempPath(),"codex_game_ocr.png"); using(Bitmap bmp=new Bitmap(w,hh)){ using(Graphics g=Graphics.FromImage(bmp)){g.CopyFromScreen(r.Left,r.Top,0,0,new Size(w,hh));} bmp.Save(png,ImageFormat.Png);} return png; }
    string MatchDictionary(string ocr){ if(dict.Count==0) LoadDictQuiet(); if(dict.Count==0) return ""; var hits=new List<string>(); foreach(var kv in dict){ if(kv.Key.Length>=2 && ocr.Contains(kv.Key)) hits.Add(kv.Value); } if(hits.Count>0) return string.Join("\r\n",hits.Distinct().ToArray()); foreach(var kv in dict.OrderByDescending(k=>k.Key.Length).Take(30000)){ if(kv.Key.Length>=8 && (ocr.Contains(kv.Key.Substring(0,Math.Min(8,kv.Key.Length))) || kv.Key.Contains(ocr.Replace("\r"," ").Replace("\n"," ").Trim()))) return kv.Value; } return ""; }
    string MatchDictionaryLines(string text){ var hits=new List<string>(); foreach(string line in text.Replace("\r","").Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries)){ string hit=MatchDictionary(line.Trim()); if(!string.IsNullOrWhiteSpace(hit)) hits.Add(hit); } if(hits.Count==0) return MatchDictionary(text); return string.Join("\r\n",hits.Distinct().ToArray()); }
    string CleanOcrText(string s)
    {
        if(string.IsNullOrWhiteSpace(s)) return "";
        var kept=new List<string>(); var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(string raw in s.Replace("\r","\n").Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries))
        {
            string line=Regex.Replace(raw.Trim(),@"\s+"," ");
            line=Regex.Replace(line,@"\\(?:[A-Za-z]+|[CNVIPG])\[[^\]]*\]","").Trim();
            if(IsLikelyOcrNoise(line)||!seen.Add(line)) continue;
            kept.Add(line); if(kept.Count>=6) break;
        }
        string result=string.Join("\r\n",kept.ToArray());
        return result.Length>520?result.Substring(0,520).Trim():result;
    }
    bool IsLikelyOcrNoise(string line)
    {
        if(string.IsNullOrWhiteSpace(line)||line.Length<2||line.Length>180) return true;
        string lower=line.ToLowerInvariant();
        string[] codeWords={"function ","const ","let ","var ","class ","public ","private ","protected ","return ","import ","require(","eval(","prototype","exception","traceback","stack trace","referenceerror","typeerror","syntaxerror"," at ","$game","scene_","window_","pluginmanager","game_interpreter","rmmz_",".js:",".json:","chrome-extension://","file://","http://","https://"};
        foreach(string word in codeWords) if(lower.Contains(word)) return true;
        if(Regex.IsMatch(line,@"^[A-Za-z_$][A-Za-z0-9_$]*(\.[A-Za-z_$][A-Za-z0-9_$]*)+\s*(?:=|\()")) return true;
        if(Regex.IsMatch(line,@"^[A-Za-z]:\\|[/\\](?:js|data|www|plugins?|node_modules)[/\\]",RegexOptions.IgnoreCase)) return true;
        if(Regex.IsMatch(line,@"^[\[\]{}();,.:=+*/_<>|&!?`~#$%^\\-]+$")) return true;
        int natural=0,symbols=0; foreach(char c in line){ if(char.IsLetter(c)||(c>=0x3040&&c<=0x30ff)||(c>=0x4e00&&c<=0x9fff)) natural++; else if(!char.IsWhiteSpace(c)&&!char.IsDigit(c)) symbols++; }
        if(natural<2) return true;
        if(symbols>10 && symbols*3>line.Length) return true;
        if(!line.Contains(" ")&&line.Length>80&&CountCjk(line)<4&&!ContainsKana(line)) return true;
        return false;
    }
    bool ContainsKana(string s){ foreach(char c in s){ if((c>=0x3040&&c<=0x30ff)||(c>=0x31f0&&c<=0x31ff)) return true; } return false; }
    int CountCjk(string s){ int n=0; foreach(char c in s){ if(c>=0x4e00&&c<=0x9fff) n++; } return n; }
    bool LooksAlreadyChinese(string s){ if(string.IsNullOrWhiteSpace(s)) return false; if(ContainsKana(s)) return false; return CountCjk(s)>=8; }
    ulong QuickBitmapHash(Bitmap bmp){ unchecked{ ulong h=1469598103934665603UL; int sx=Math.Max(1,bmp.Width/48),sy=Math.Max(1,bmp.Height/36); for(int y=0;y<bmp.Height;y+=sy) for(int x=0;x<bmp.Width;x+=sx){ Color c=bmp.GetPixel(x,y); int v=(c.R+c.G+c.B)/3; h^=(byte)v; h*=1099511628211UL; } return h; } }
    string RunPowerShellOcr(string png)
    {
        string ps=@"
Add-Type -AssemblyName System.Runtime.WindowsRuntime
`$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
`$null=[Windows.Globalization.Language,Windows.Foundation,ContentType=WindowsRuntime]
`$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Foundation,ContentType=WindowsRuntime]
`$null=[Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
function AsTask(`$op,[Type]`$t){`$m=[System.WindowsRuntimeSystemExtensions].GetMethods()|?{`$_.Name -eq 'AsTask' -and `$_.IsGenericMethodDefinition -and `$_.GetParameters().Count -eq 1 -and `$_.ToString() -like '*IAsyncOperation*'}|select -first 1; `$m.MakeGenericMethod(`$t).Invoke(`$null,@(`$op))}
function Await(`$op,[Type]`$t){`$task=AsTask `$op `$t; `$task.Wait(); `$task.Result}
`$f=Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync('"+png.Replace("'","''")+@"')) ([Windows.Storage.StorageFile])
`$st=Await (`$f.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
`$d=Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync(`$st)) ([Windows.Graphics.Imaging.BitmapDecoder])
`$sb=Await (`$d.GetSoftwareBitmapAsync([Windows.Graphics.Imaging.BitmapPixelFormat]::Bgra8,[Windows.Graphics.Imaging.BitmapAlphaMode]::Premultiplied)) ([Windows.Graphics.Imaging.SoftwareBitmap])
`$e=[Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage((New-Object Windows.Globalization.Language ""ja-JP"")); if(`$null -eq `$e){ `$e=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }
`$r=Await (`$e.RecognizeAsync(`$sb)) ([Windows.Media.Ocr.OcrResult])
`$r.Text
";
        string psfile=Path.Combine(Path.GetTempPath(),"codex_ocr.ps1"); File.WriteAllText(psfile,ps,new UTF8Encoding(false)); var p=new Process(); p.StartInfo.FileName="powershell.exe"; p.StartInfo.Arguments="-NoProfile -ExecutionPolicy Bypass -File \""+psfile+"\""; p.StartInfo.UseShellExecute=false; p.StartInfo.RedirectStandardOutput=true; p.StartInfo.RedirectStandardError=true; p.StartInfo.CreateNoWindow=true; p.Start(); string outp=p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(15000); return outp;
    }
}

static class RpgText
{
    const string BackupSuffix=".bak_codex_original";
    static string Digest(string path){
        using(var stream=File.OpenRead(path))
        using(var sha=System.Security.Cryptography.SHA256.Create())
            return Convert.ToBase64String(sha.ComputeHash(stream));
    }
    static void CheckFile(string path){
        for(string p=Path.GetFullPath(path);p!=null;p=Path.GetDirectoryName(p)){
            try{if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("跳过链接："+p);}
            catch(FileNotFoundException){}
            catch(DirectoryNotFoundException){}
        }
    }
    public static string Snapshot(string root,string f){
        string prefix=Path.GetFullPath(root).TrimEnd('\\')+"\\";
        if(!Path.GetFullPath(f).StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new IOException("目标不在项目内："+f);
        CheckFile(f);
        return Digest(f);
    }
    static byte[] Context(string f){return Encoding.UTF8.GetBytes(Path.GetFullPath(f).ToUpperInvariant());}
    static void SaveState(string f,string original,string old,string next){
        string state=f+BackupSuffix+".state",tmp=state+"."+Guid.NewGuid().ToString("N")+".tmp";
        byte[] data=ProtectedData.Protect(Encoding.UTF8.GetBytes(original+"\n"+old+"\n"+next),Context(f),DataProtectionScope.CurrentUser);
        try{
            File.WriteAllText(tmp,"HH3:"+Convert.ToBase64String(data),Encoding.UTF8);
            if(File.Exists(state))File.Replace(tmp,state,null);else File.Move(tmp,state);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static string[] ReadState(string f){
        string state=f+BackupSuffix+".state",s=File.ReadAllText(state);
        if(!s.StartsWith("HH3:",StringComparison.Ordinal)){
            var old=File.ReadAllLines(state);
            if(old.Length==3&&old.All(x=>Regex.IsMatch(x,@"^[A-Za-z0-9+/]{43}=$")))return old;
            throw new IOException("旧版状态记录损坏："+f);
        }
        try{
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s.Substring(4)),Context(f),DataProtectionScope.CurrentUser)).Split('\n');
        }catch(Exception ex){throw new IOException("状态校验失败，请使用原 Windows 用户及原目录："+f,ex);}
    }
    static bool Verify(string f){
        string backup=f+BackupSuffix,state=backup+".state";
        CheckFile(f);CheckFile(backup);CheckFile(state);
        if(!File.Exists(backup)&&!File.Exists(state))return false;
        if(!File.Exists(f))throw new IOException("原文件缺失："+f);
        string current=Digest(f);
        if(!File.Exists(state)){
            if(Digest(backup)!=current)throw new IOException("缺少校验记录："+f);
            File.Delete(backup);
            return false;
        }
        var hashes=ReadState(f);
        if(hashes.Length!=3||!hashes.Contains(current))throw new IOException("游戏文件已有其他修改，停止覆盖："+f);
        if(!File.Exists(backup)){
            if(hashes[0]!=current)throw new IOException("原版备份缺失："+f);
            File.Delete(state);
            return false;
        }
        if(hashes[0]!=Digest(backup))throw new IOException("备份已有其他修改："+f);
        return true;
    }
    public static void Commit(string f,string text,string expected){
        string tmp=f+"."+Guid.NewGuid().ToString("N")+".tmp",backup=f+BackupSuffix;
        bool tracked=Verify(f);
        if(Digest(f)!=expected)throw new IOException("读取后文件已变化："+f);
        try{
            File.WriteAllText(tmp,text,new UTF8Encoding(false));
            string next=Digest(tmp);
            if(expected==next)return;
            string original=tracked?Digest(backup):expected;
            SaveState(f,original,expected,next);
            if(Digest(f)!=expected)throw new IOException("写入前文件已变化："+f);
            File.Replace(tmp,f,tracked?null:backup);
            if(Digest(backup)!=original||Digest(f)!=next)throw new IOException("写入校验失败："+f);
            SaveState(f,original,next,next);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    public static IEnumerable<string> Dirs(string root){
        CheckFile(root);
        var stack=new Stack<string>();stack.Push(root);
        while(stack.Count!=0){
            string dir=stack.Pop();
            yield return dir;
            foreach(string child in Directory.GetDirectories(dir)){
                if((File.GetAttributes(child)&FileAttributes.ReparsePoint)==0)stack.Push(child);
            }
        }
    }
    static List<string> Tracked(string root){
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string plugin=Plugin(root);
        foreach(string dir in Dirs(root)){
            foreach(string p in Directory.GetFiles(dir,"*"+BackupSuffix+"*")){
                string suffix=p.EndsWith(BackupSuffix+".state",StringComparison.OrdinalIgnoreCase)?BackupSuffix+".state":BackupSuffix;
                if(!p.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))continue;
                string f=p.Substring(0,p.Length-suffix.Length);
                if(!f.EndsWith(".json",StringComparison.OrdinalIgnoreCase)&&!string.Equals(f,plugin,StringComparison.OrdinalIgnoreCase)){
                    if(Path.GetFileName(f).Equals("plugins.js",StringComparison.OrdinalIgnoreCase))throw new IOException("请先检查游戏目录结构："+f);
                    continue;
                }
                if(files.Add(f)&&!Verify(f))files.Remove(f);
            }
        }
        return files.ToList();
    }
    static string Legacy(string root,List<string> files){
        string f=Plugin(root);
        if(string.IsNullOrEmpty(f)||!File.Exists(f)||files.Contains(f,StringComparer.OrdinalIgnoreCase))return null;
        CheckFile(f);
        string source=File.ReadAllText(f),clean=Original(source);
        if(clean==source)return null;
        if(clean.Contains(Start)||!source.EndsWith(End,StringComparison.Ordinal))throw new IOException("旧菜单补丁结构异常："+f);
        foreach(string old in Directory.GetFiles(Path.GetDirectoryName(f),"plugins.js.bak_codex_*")){
            if(!Regex.IsMatch(old,@"\.bak_codex_[a-fA-F0-9]{32}$"))continue;
            CheckFile(old);
            if(File.ReadAllText(old)==clean)return old;
        }
        throw new IOException("无法验证旧菜单原版，已保留现场："+f);
    }
    public static void Preflight(string root){
        if(Legacy(root,Tracked(root))!=null)throw new IOException("请先卸载旧版菜单补丁，再写入新版本。");
    }
    public static int Uninstall(string root){
        var files=Tracked(root);
        string legacy=Legacy(root,files);
        if(legacy!=null)files.Add(Plugin(root));
        foreach(string f in files){
            bool old=legacy!=null&&f==Plugin(root);
            string backup=old?legacy:f+BackupSuffix;
            string expected=Snapshot(root,f);
            if(old){
                if(Legacy(root,new List<string>())!=legacy)throw new IOException("旧插件已变化："+f);
            }else if(!Verify(f))throw new IOException("备份状态已变化："+f);
            string tmp=f+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.Copy(backup,tmp,false);
                if(Digest(f)!=expected||Digest(tmp)!=Digest(backup))throw new IOException("恢复前文件已变化："+f);
                File.Replace(tmp,f,null);
                if(Digest(f)!=Digest(backup))throw new IOException("还原校验失败："+f);
                if(!old){
                    File.Delete(backup);
                    File.Delete(backup+".state");
                }
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        return files.Count;
    }
    public static string Data(string root)
    {
        foreach(string d in new[]{Path.Combine(root,"data"),Path.Combine(root,"www","data")})
            if(File.Exists(Path.Combine(d,"System.json")) && (File.Exists(Path.Combine(d,"Actors.json")) || File.Exists(Path.Combine(d,"..","js","plugins.js"))))return d;
        return null;
    }

    static readonly Regex Control=new Regex(@"\\(?:[a-zA-Z]+(?:\[[^\]\r\n]*\])?|[.!|><^{}$\\])|<[^>\r\n]+>|%\d+",RegexOptions.Compiled);
    public static bool HasWords(string s){
        return !string.IsNullOrWhiteSpace(s)&&Control.Replace(s,"").Any(char.IsLetter);
    }
    public static bool Safe(string s,string t){
        return HasWords(s)&&PlaceholderProtector.Valid(s,t)&&Control.Matches(s).Cast<Match>().Select(x=>x.Value)
            .SequenceEqual(Control.Matches(t).Cast<Match>().Select(x=>x.Value));
    }

    // Only visit display slots. Never rewrite a resource just because its value is in the dictionary.
    public static void Visit(object obj,string file,string path,Func<string,string,string> edit)
    {
        var a=obj as object[];
        if(a!=null){
            for(int i=0;i<a.Length;i++) Visit(a[i],file,path+"/"+i,edit);
            return;
        }
        var d=obj as Dictionary<string,object>;
        if(d==null)return;
        object code,pars;
        if(d.TryGetValue("code",out code)&&d.TryGetValue("parameters",out pars)){
            var p=pars as object[];
            if(p==null)return;
            string c=Convert.ToString(code);
            int idx=c=="401"||c=="405"?0:c=="101"?4:c=="402"||c=="320"||c=="324"||c=="325"?1:-1;
            if(idx>=0&&idx<p.Length&&p[idx] is string)p[idx]=edit(path+"/parameters/"+idx,(string)p[idx]);
            if(c=="102"&&p.Length>0)Strings(p[0],path+"/parameters/0",edit);
            return;
        }
        foreach(string key in d.Keys.ToArray()){
            string k=path+"/"+key;
            if(file=="System.json"){
                if(path=="$"&&new[]{"armorTypes","elements","equipTypes","skillTypes","weaponTypes"}.Contains(key))Strings(d[key],k,edit);
                else if(path=="$/terms"&&key!="messages")Strings(d[key],k,edit);
                else if(k=="$/terms"||k=="$/terms/messages")Visit(d[key],file,k,edit);
                else if((path=="$/terms/messages"||k=="$/gameTitle"||k=="$/currencyUnit")&&d[key] is string)d[key]=edit(k,(string)d[key]);
                continue;
            }
            if(key=="events"||key=="list"||key=="pages"){Visit(d[key],file,k,edit);continue;}
            if(!(d[key] is string))continue;
            bool display=key=="displayName"&&file.StartsWith("Map")&&path=="$";
            if(path.LastIndexOf('/')==1&&Database.Contains(file)&&Fields.Contains(key))display=true;
            if(display)d[key]=edit(k,(string)d[key]);
        }
    }
    static readonly HashSet<string> Database=new HashSet<string>{"Actors.json","Classes.json","Skills.json","Items.json","Weapons.json","Armors.json","Enemies.json","States.json"};
    public static bool GameFile(string name){
        return Database.Contains(name)||name=="System.json"||name=="CommonEvents.json"||name=="Troops.json"||Regex.IsMatch(name,@"^Map\d+\.json$");
    }
    static readonly HashSet<string> Fields=new HashSet<string>{"name","nickname","profile","description","message1","message2","message3","message4"};
    static void Strings(object obj,string path,Func<string,string,string> edit){
        var a=obj as object[];
        if(a!=null)for(int i=0;i<a.Length;i++)if(a[i] is string)a[i]=edit(path+"/"+i,(string)a[i]);
    }

    const string Start="\n// Hanhua 10.2 menu begin\n";
    const string End="\n// Hanhua 10.2 menu end\n";
    static readonly Dictionary<string,string> Menu=new Dictionary<string,string>{
        {"Credits","制作人员"},{"New Game","新游戏"},{"Continue","继续"},{"Options","选项"},{"Quit","退出"},{"Exit","退出"},{"Gallery","鉴赏"},{"Load Game","读取存档"},{"Save Game","保存游戏"},{"Item","物品"},{"クレジット","制作人员"},{"ニューゲーム","新游戏"},{"コンティニュー","继续"},{"オプション","选项"}
    };
    // Rendering-only defaults. Do not seed the project-wide dialogue or JSON dictionary.
    static readonly Dictionary<string,string> InterfaceLabels=new Dictionary<string,string>{
        {"Options","选项"},{"Settings","设置"},{"Credits","制作人员"},{"Screen","画面"},{"Full Screen","全屏"},{"Fullscreen","全屏"},
        {"Window Mode","窗口模式"},{"Windowed","窗口化"},{"Stretch Screen","拉伸画面"},{"Stretch Mode","拉伸模式"},
        {"Vertical","垂直"},{"Horizontal","水平"},{"Add Padding","添加边距"},{"Enhanced Effects","增强特效"},
        {"Text","文本"},{"Text Speed","文字速度"},{"Volume","音量"},{"Master Volume","主音量"},{"BGM Volume","背景音乐音量"},
        {"BGS Volume","环境音量"},{"SE Volume","音效音量"},{"ME Volume","音乐效果音量"},{"Voice Volume","语音音量"},
        {"ON","开"},{"OFF","关"},{"On","开"},{"Off","关"},{"Switch Category","切换分类"},{"Select","选择"},{"Back","返回"},
        {"Confirm","确认"},{"Cancel","取消"},{"Apply","应用"},{"Reset","重置"},{"Restore Defaults","恢复默认设置"},
        {"Always Dash","始终冲刺"},{"Command Remember","记忆指令"},{"Touch UI","触控界面"},{"Autosave","自动保存"},
        {"Graphics","图形"},{"Audio","音频"},{"Controls","操作"},{"General","常规"},{"Language","语言"},{"Resolution","分辨率"},
        {"Display","显示"},{"Keyboard","键盘"},{"Gamepad","手柄"},{"Save","保存"},{"Load","读取"},{"Delete","删除"},
        {"Save Game","保存游戏"},{"Load Game","读取存档"},{"Empty","空白"},{"Return to Title","返回标题"},{"Exit Game","退出游戏"},
        {"Next Page","下一页"},{"Previous Page","上一页"},{"Page Up","上一页"},{"Page Down","下一页"},{"Close","关闭"}
    };
    static readonly Dictionary<string,string> CreditControls=new Dictionary<string,string>{
        {"Fast Scroll","快速滚动"},{"Scroll","滚动"},{"Back","返回"}
    };
    static string Plugin(string root){
        string data=Data(root);
        return data==null?null:Path.Combine(Path.GetDirectoryName(data),"js","plugins.js");
    }
    static string Original(string text){
        int i=text.IndexOf(Start,StringComparison.Ordinal);
        if(i<0)return text;
        int j=text.IndexOf(End,i,StringComparison.Ordinal);
        if(j<0)throw new IOException("菜单补丁标记不完整，已停止写入。");
        return text.Remove(i,j+End.Length-i);
    }
    public static IEnumerable<string> Labels(string root,Dictionary<string,string> map){
        string f=Plugin(root);
        if(!File.Exists(f))yield break;
        string source=Original(File.ReadAllText(f));
        // Plain RPG Maker plugin settings can also expose custom menu labels.
        foreach(Match match in Regex.Matches(source,@"(?i)""(?:commandName|commandText|menuLabel|buttonText|menuText|commandLabel|optionName|optionLabel|categoryName|categoryLabel|helpText|buttonLabel)""\s*:\s*""([^""\\\r\n]{2,60})""").Cast<Match>().GroupBy(m=>m.Groups[1].Value).Select(g=>g.First())){
            string text=match.Groups[1].Value;
            if(!Menu.ContainsKey(text)&&ProjectScanner.ShouldTranslateText(text))yield return text;
        }
        foreach(var kv in Menu){
            if(!Regex.IsMatch(source,@"(?<![A-Za-z0-9_])"+Regex.Escape(kv.Key).Replace(@"\ ",@"(?: |\\x20)") +@"(?![A-Za-z0-9_])"))continue;
            string value;
            if(!map.TryGetValue(kv.Key,out value)||string.IsNullOrWhiteSpace(value)||value==kv.Key)map[kv.Key]=kv.Value;
            yield return kv.Key;
        }
    }
    public static int Patch(string root,Dictionary<string,string> map){
        string f=Plugin(root);
        if(!File.Exists(f))return 0;
        string expected=Snapshot(root,f);
        string before=File.ReadAllText(f), after=Original(before);
        if(map!=null){
            var labels=Labels(root,map).Where(k=>map.ContainsKey(k)&&RpgText.Safe(k,map[k])).ToDictionary(k=>k,k=>map[k]);
            
            foreach(var kv in InterfaceLabels)if(!labels.ContainsKey(kv.Key))labels[kv.Key]=kv.Value;
            var serializer=new JavaScriptSerializer();
            string credits=serializer.Serialize(CreditControls).Replace("\u2028","\\u2028").Replace("\u2029","\\u2029");
            string json=serializer.Serialize(labels).Replace("\u2028","\\u2028").Replace("\u2029","\\u2029");
            after+=Start+@";(function(m,credits){
function display(s){
    if(typeof s!=='string'||!s||typeof SceneManager==='undefined')return s;
    var scene=SceneManager._scene;
    if(!scene)return s;
    var isCredits=(typeof Scene_CreditsPage==='function'&&scene instanceof Scene_CreditsPage)||/^Scene_Credits/.test(scene.constructor.name);
    if(!isCredits&&!(typeof Scene_Options==='function'&&scene instanceof Scene_Options)&&
       !(typeof Scene_Title==='function'&&scene instanceof Scene_Title)&&
       !/^Scene_(?:Options|Menu|Save|Load)$/.test(scene.constructor.name))return s;
    var table=isCredits?credits:m;
    var a=/^((?:(?:\\|\x1b)(?:I|C|FS)\[\d+\]|\s)*)([A-Z0-9\/+^<>-]+:\s*)?(.+?)(\s*)$/i.exec(s);
    if(!a||(isCredits&&!a[2])||!Object.prototype.hasOwnProperty.call(table,a[3]))return s;
    return a[1]+(a[2]||'')+table[a[3]]+a[4];
}
function wrap(p,key){
    var original=p[key];
    if(typeof original!=='function')return;
    p[key]=function(){if(arguments.length)arguments[0]=display(arguments[0]);return original.apply(this,arguments);};
}
if(typeof Bitmap!=='undefined'){
    wrap(Bitmap.prototype,'drawText');
    wrap(Bitmap.prototype,'measureTextWidth');
}
if(typeof Window_Base!=='undefined')wrap(Window_Base.prototype,'createTextState');
})("+json+","+credits+");"+End;
        }
        if(before==after)return 0;
        if(map==null)throw new IOException("请使用校验卸载。");
        Commit(f,after,expected);
        return 1;
    }
}

static class JsonWriteBackUtil
{
    public static int WriteBackJsonFiles(string root, IEnumerable<string> candidateFiles, Dictionary<string,string> map, Action<string> log)
    {
        int total=0;
        var ser=new JavaScriptSerializer();
        ser.MaxJsonLength=int.MaxValue;
        var files=candidateFiles.Where(File.Exists).Where(f=>!ProjectScanner.IsDictionaryLikeFile(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string data=RpgText.Data(root);
        RpgText.Preflight(root);
        if(data!=null)files=Directory.GetFiles(data,"*.json").Where(f=>RpgText.GameFile(Path.GetFileName(f))).ToList();
        foreach(var file in files) total += WriteBackOneJson(root,file,map,ser,log);
        if(total==0 && data==null)
        {
            log("表格来源未命中真实数据，开始全量扫描游戏 JSON 写回。 ");
            foreach(var file in ProjectScanner.EnumerateGameJsonFiles(root).Take(1200)) total += WriteBackOneJson(root,file,map,ser,log);
        }
        return total+RpgText.Patch(root,map);
    }

    public static int WriteBackOneJson(string root, string file, Dictionary<string,string> map, JavaScriptSerializer ser, Action<string> log)
    {
        try
        {
            string expected=RpgText.Snapshot(root,file);
            var obj=ser.DeserializeObject(File.ReadAllText(file,Encoding.UTF8));
            int c=0;
            string data=RpgText.Data(root);
            if(data==null)c=ReplaceStrings(obj,map);
            else {
                if(!RpgText.GameFile(Path.GetFileName(file))||!string.Equals(Path.GetDirectoryName(file),data,StringComparison.OrdinalIgnoreCase))return 0;
                RpgText.Visit(obj,Path.GetFileName(file),"$",(path,s)=>{
                    string t;
                    if(map.TryGetValue(s,out t)&&s!=t&&RpgText.Safe(s,t)){c++;return t;}
                    return s;
                });
            }
            if(c>0)
            {
                RpgText.Commit(file,ser.Serialize(obj),expected);
                log("JSON写回："+ProjectScanner.Rel(root,file)+" / "+c+" 处");
                return c;
            }
        }
        catch(Exception ex)
        {
            if(ex is IOException||ex is UnauthorizedAccessException||ex is CryptographicException)throw;
            log("JSON写回跳过："+Path.GetFileName(file)+" / "+ex.Message);
        }
        return 0;
    }

    public static int ReplaceStrings(object obj, Dictionary<string,string> map)
    {
        int n=0;
        var dictObj=obj as Dictionary<string,object>;
        if(dictObj!=null)
        {
            var keys=dictObj.Keys.ToList();
            foreach(var k in keys)
            {
                var s=dictObj[k] as string;
                if(s!=null)
                {
                    string t;
                    if(map.TryGetValue(s,out t) && !string.IsNullOrWhiteSpace(t))
                    {
                        dictObj[k]=t;
                        n++;
                    }
                }
                else n+=ReplaceStrings(dictObj[k],map);
            }
            return n;
        }
        var arr=obj as object[];
        if(arr!=null)
        {
            for(int i=0;i<arr.Length;i++)
            {
                var s=arr[i] as string;
                if(s!=null)
                {
                    string t;
                    if(map.TryGetValue(s,out t) && !string.IsNullOrWhiteSpace(t))
                    {
                        arr[i]=t;
                        n++;
                    }
                }
                else n+=ReplaceStrings(arr[i],map);
            }
        }
        return n;
    }
}
static class RpgJsPluginUtil
{
    public sealed class JsStringToken
    {
        public int Start;
        public int End;
        public char Quote;
        public string Decoded;
    }

    static readonly Regex ReKana = new Regex(@"[ぁ-んァ-ヶ]", RegexOptions.Compiled);
    static readonly Regex ReTemplateExpr = new Regex(@"\$\{[^{}\r\n]+\}", RegexOptions.Compiled);
    static readonly Regex ReUnsafeCall = new Regex(@"(?:parameters|loadPicture|loadBitmap|loadSystem|loadTitle\d*|loadAnimation|loadFace|loadCharacter|loadSe|loadBgm|loadBgs|loadMe|require|toLocaleString|getElementById|querySelector|querySelectorAll|addEventListener|createElement|RegExp|Error|console\.(?:log|warn|error)|PluginManager\.registerCommand)\s*\(\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    static bool IsRegexPreceder(char prevNonWs)
    {
        return prevNonWs == '\0' || "=(,[!&|?:;{}\n+-*%^~<>".IndexOf(prevNonWs) >= 0;
    }

    public static List<JsStringToken> ExtractSafeDisplayTokens(string src)
    {
        var tokens = new List<JsStringToken>();
        if (string.IsNullOrEmpty(src)) return tokens;
        int n = src.Length;
        char prevNonWs = '\0';
        int i = 0;
        while (i < n)
        {
            char c = src[i];
            if (c == '/' && i + 1 < n && src[i + 1] == '/')
            {
                i += 2;
                while (i < n && src[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < n && src[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/')) i++;
                i = Math.Min(n, i + 2);
                continue;
            }
            if (c == '/' && IsRegexPreceder(prevNonWs))
            {
                // Skip regex literal /.../flags
                i++;
                bool inClass = false;
                while (i < n && src[i] != '\n')
                {
                    if (src[i] == '\\') { i += 2; continue; }
                    if (src[i] == '[') inClass = true;
                    else if (src[i] == ']') inClass = false;
                    else if (src[i] == '/' && !inClass) { i++; break; }
                    i++;
                }
                while (i < n && char.IsLetter(src[i])) i++;
                prevNonWs = ')';
                continue;
            }
            if (c == '"' || c == '\'' || c == '`')
            {
                int start = i;
                char quote = c;
                i++;
                var sb = new StringBuilder();
                bool closed = false;
                bool complexTemplate = false;
                int braceDepth = 0;
                while (i < n)
                {
                    char ch = src[i];
                    if (ch == '\\' && i + 1 < n)
                    {
                        char nxt = src[i + 1];
                        if (nxt == 'n') sb.Append('\n');
                        else if (nxt == 'r') sb.Append('\r');
                        else if (nxt == 't') sb.Append('\t');
                        else if (nxt == '\\' || nxt == '"' || nxt == '\'' || nxt == '`') sb.Append(nxt);
                        else { sb.Append('\\'); sb.Append(nxt); }
                        i += 2;
                        continue;
                    }
                    if (quote == '`' && ch == '$' && i + 1 < n && src[i + 1] == '{')
                    {
                        braceDepth++;
                        if (braceDepth > 1) complexTemplate = true;
                        sb.Append("${");
                        i += 2;
                        continue;
                    }
                    if (quote == '`' && braceDepth > 0)
                    {
                        if (ch == '{') { complexTemplate = true; braceDepth++; }
                        else if (ch == '}') braceDepth--;
                        else if (ch == '`' || ch == '\n') complexTemplate = true;
                        sb.Append(ch);
                        i++;
                        continue;
                    }
                    if (ch == quote) { closed = true; i++; break; }
                    if (quote != '`' && (ch == '\r' || ch == '\n')) break;
                    sb.Append(ch);
                    i++;
                }
                int end = i;
                if (closed && !complexTemplate)
                {
                    string decoded = sb.ToString();
                    if (IsSafeJsDisplayString(src, start, end, decoded))
                        tokens.Add(new JsStringToken { Start = start, End = end, Quote = quote, Decoded = decoded });
                }
                prevNonWs = ')';
                continue;
            }
            if (!char.IsWhiteSpace(c)) prevNonWs = c;
            i++;
        }
        return tokens;
    }

    static bool IsSafeJsDisplayString(string src, int start, int end, string decoded)
    {
        if (string.IsNullOrWhiteSpace(decoded)) return false;
        string trimmed = decoded.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 500) return false;
        if (!ReKana.IsMatch(trimmed)) return false; // only natural Japanese UI/dialogue literals, never touch code/ASCII identifiers
        if (!ProjectScanner.ShouldTranslateText(trimmed)) return false;

        // Skip object property keys like { "強化": ... }
        int p = end;
        while (p < src.Length && (src[p] == ' ' || src[p] == '\t')) p++;
        if (p < src.Length && src[p] == ':') return false;

        // Skip unsafe engine/loader/console calls right before this string
        int lookBack = Math.Max(0, start - 64);
        string before = src.Substring(lookBack, start - lookBack);
        if (ReUnsafeCall.IsMatch(before)) return false;

        return true;
    }

    static bool TemplateExpressionsPreserved(string orig, string tr)
    {
        var mOrig = ReTemplateExpr.Matches(orig);
        if (mOrig.Count == 0) return true;
        foreach (Match m in mOrig)
            if (!tr.Contains(m.Value)) return false;
        return true;
    }

    static string EncodeForJsQuote(string text, char quote)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (char ch in text)
        {
            if (ch == '\\') sb.Append("\\\\");
            else if (ch == '\r') sb.Append("\\r");
            else if (ch == '\n') sb.Append("\\n");
            else if (ch == '\t') sb.Append("\\t");
            else if (ch == quote) { sb.Append('\\'); sb.Append(quote); }
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    public static void Scan(string root, string rpgDataDir, List<TextEntry> list, Dictionary<string, string> map, Func<bool> isCancelled)
    {
        if (string.IsNullOrEmpty(rpgDataDir)) return;
        string pluginsDir = Path.Combine(Path.GetDirectoryName(rpgDataDir), "js", "plugins");
        if (!Directory.Exists(pluginsDir)) return;
        foreach (string f in Directory.GetFiles(pluginsDir, "*.js", SearchOption.TopDirectoryOnly).Take(200))
        {
            if (isCancelled != null && isCancelled()) break;
            string fn = Path.GetFileName(f).ToLowerInvariant();
            if (fn.EndsWith(".min.js") || fn.StartsWith("rpg_") || fn.StartsWith("rmmz_") || fn.StartsWith("pixi")) continue;
            try
            {
                if (new FileInfo(f).Length > 2L * 1024 * 1024) continue;
                string src = File.ReadAllText(f, Encoding.UTF8);
                var tokens = ExtractSafeDisplayTokens(src);
                var seenLocal = new HashSet<string>(StringComparer.Ordinal);
                foreach (var tk in tokens)
                {
                    if (!seenLocal.Add(tk.Decoded)) continue;
                    string t;
                    map.TryGetValue(tk.Decoded, out t);
                    list.Add(new TextEntry
                    {
                        Status = string.IsNullOrWhiteSpace(t) ? "未译" : "已译",
                        File = ProjectScanner.Rel(root, f),
                        Path = "js/" + tk.Start,
                        Original = tk.Decoded,
                        Translation = t,
                        Kind = "rpg-js"
                    });
                }
            }
            catch { }
        }
    }

    public static int WriteBackOneJs(string fullPath, Dictionary<string, string> map)
    {
        if (!File.Exists(fullPath) || map == null || map.Count == 0) return 0;
        byte[] rawBytes = File.ReadAllBytes(fullPath);
        bool hasBom = rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF;
        Encoding enc = new UTF8Encoding(hasBom);
        string src = enc.GetString(rawBytes, hasBom ? 3 : 0, rawBytes.Length - (hasBom ? 3 : 0));
        var tokens = ExtractSafeDisplayTokens(src);
        if (tokens.Count == 0) return 0;

        var edits = new List<Tuple<int, int, string>>();
        foreach (var tk in tokens)
        {
            string tr;
            if (!map.TryGetValue(tk.Decoded, out tr) || string.IsNullOrWhiteSpace(tr) || tr == tk.Decoded) continue;
            if (!PlaceholderProtector.Valid(tk.Decoded, tr)) continue;
            if (tk.Quote == '`' && !TemplateExpressionsPreserved(tk.Decoded, tr)) continue;
            string replacement = tk.Quote + EncodeForJsQuote(tr, tk.Quote) + tk.Quote;
            edits.Add(Tuple.Create(tk.Start, tk.End, replacement));
        }
        if (edits.Count == 0) return 0;

        var sb = new StringBuilder(src.Length + 256);
        int cursor = 0;
        foreach (var ed in edits)
        {
            sb.Append(src, cursor, ed.Item1 - cursor);
            sb.Append(ed.Item3);
            cursor = ed.Item2;
        }
        sb.Append(src, cursor, src.Length - cursor);

        string bak = fullPath + ".bak_hanhua_js_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
        File.Copy(fullPath, bak, false);
        string tmp = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), enc);
        File.Replace(tmp, fullPath, null);
        return edits.Count;
    }

    public static int WriteBackAll(string root, List<TextEntry> entries, Dictionary<string, string> map, Action<string> log)
    {
        if (entries == null || entries.Count == 0) return 0;
        var jsFiles = entries.Where(e => e != null && e.Kind == "rpg-js" && !string.IsNullOrWhiteSpace(e.Translation) && !string.IsNullOrWhiteSpace(e.File))
            .Select(e => e.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int total = 0;
        foreach (string rel in jsFiles)
        {
            string full = Path.Combine(root, rel);
            try
            {
                int c = WriteBackOneJs(full, map);
                if (c > 0)
                {
                    if (log != null) log("RPG插件JS写回：" + rel + " / " + c + " 处");
                    total += c;
                }
            }
            catch (Exception ex) { if (log != null) log("RPG插件JS写回跳过：" + rel + " / " + ex.Message); }
        }
        return total;
    }
}

static class ProjectScanner
{
    public static List<TextEntry> Scan(string root, Dictionary<string,string> map)
    {
        return Scan(root, map, null);
    }
    public static List<TextEntry> Scan(string root, Dictionary<string,string> map, Func<bool> isCancelled)
    {
        var list=new List<TextEntry>();
        if(IsRenPyRoot(root))
        {
            ScanRenPy(root,list,map);
            
            return list.GroupBy(e=>e.Original).Select(g=>g.First()).Take(200000).ToList();
        }

        var dirs=new List<string>();
        string data=Path.Combine(root,"www","data");
        if(!Directory.Exists(data))data=Path.Combine(root,"data");
        dirs.Add(File.Exists(Path.Combine(data,"System.json"))?data:root);
        foreach(var redirect in ReadRedirectFolders(root)) if(!redirect.StartsWith(root.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) dirs.Add(redirect);
        var roots=dirs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var jsonFiles=roots.SelectMany(d=>SafeEnumerateFiles(d,"*.json")).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f=>!ShouldSkipScanPath(f)&&!Path.GetFileName(f).ToLowerInvariant().Contains("package")&&!IsDictionaryLikeFile(f)).Take(600).ToList();
        string rpg=RpgText.Data(root);
        if(rpg!=null){
            foreach(string label in RpgText.Labels(root,map)){
                string value;
                map.TryGetValue(label,out value);
                list.Add(Make(string.IsNullOrWhiteSpace(value)?"未译":"已译",Rel(root,Path.Combine(Path.GetDirectoryName(rpg),"js","plugins.js")),"menu/"+label,label,value,"menu"));
            }
            RpgJsPluginUtil.Scan(root, rpg, list, map, isCancelled);
        }
        object listSync=new object();
        System.Threading.Tasks.Parallel.ForEach(jsonFiles,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=4},(f, loopState)=>
        {
            if(isCancelled != null && isCancelled()){ loopState.Stop(); return; }
            try
            {
                var local=new List<TextEntry>(); var ser=new JavaScriptSerializer(); ser.MaxJsonLength=int.MaxValue;
                var obj=ser.DeserializeObject(File.ReadAllText(f,Encoding.UTF8)); 
                if(rpg==null)Walk(obj,Rel(root,f),"$",local,map,"json");
                else if(RpgText.GameFile(Path.GetFileName(f))&&string.Equals(Path.GetDirectoryName(f),rpg,StringComparison.OrdinalIgnoreCase))
                    RpgText.Visit(obj,Path.GetFileName(f),"$",(p,s)=>{if(RpgText.HasWords(s))AddText(root,f,p,s,local,map,"json");return s;});
                if(local.Count>0) lock(listSync) list.AddRange(local);
            }
            catch{}
        });
        var seenFiles=new HashSet<string>(jsonFiles,StringComparer.OrdinalIgnoreCase);
        foreach(var baseDir in roots){
            if(isCancelled != null && isCancelled()) break;
            foreach(var f in SafeEnumerateFiles(baseDir,"*.csv").Take(200)){ if(isCancelled != null && isCancelled()) break; if(seenFiles.Add(f)&&!ShouldSkipScanPath(f)) ScanCsv(root,f,list,map); }
            foreach(var f in SafeEnumerateFiles(baseDir,"*.ks").Take(300)){ if(isCancelled != null && isCancelled()) break; if(seenFiles.Add(f)&&!ShouldSkipScanPath(f)) ScanPlainText(root,f,list,map,"ks"); }
            foreach(var f in SafeEnumerateFiles(baseDir,"*.txt").Take(300)){ if(isCancelled != null && isCancelled()) break; if(seenFiles.Add(f)&&!ShouldSkipScanPath(f)) ScanPlainText(root,f,list,map,"txt"); }
        }
        // 默认快扫：二进制 DAT/BIN 深扫容易慢且误命中，保留写回能力但不在普通扫描中强制跑。
        
        return list.GroupBy(e=>e.Original).Select(g=>g.First()).Take(200000).ToList();
    }
    static bool ShouldSkipScanPath(string file)
    {
        string p=(file??"").Replace('/','\\').ToLowerInvariant();
        string[] skipped={"\\node_modules\\","\\cache\\","\\save\\","\\saves\\","\\movies\\","\\audio\\","\\fonts\\","\\img\\spines\\","\\images\\spines\\","\\bepinex\\","\\monobleedingedge\\","\\汉化备份-","\\.hanhua-","\\codex_unpacked_cache\\"};
        return skipped.Any(part=>p.Contains(part));
    }
    static IEnumerable<string> SafeEnumerateFiles(string root,string pattern)
    {
        var stack=new Stack<string>();stack.Push(root);
        while(stack.Count>0){
            string dir=stack.Pop();string[] files;
            try{
                foreach(string sub in Directory.GetDirectories(dir))
                    if(!ShouldSkipScanPath(sub+Path.DirectorySeparatorChar)&&(File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0)stack.Push(sub);
                files=Directory.GetFiles(dir,pattern);
            }catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
            foreach(string file in files){
                long size;
                try{size=new FileInfo(file).Length;}catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                if(size<=20L*1024*1024)yield return file;
            }
        }
    }

    public static bool IsRenPyRoot(string root)
    {
        if(!Directory.Exists(root)) return false;
        return Directory.Exists(Path.Combine(root,"game")) && (Directory.Exists(Path.Combine(root,"renpy")) || Directory.GetFiles(root,"*.py",SearchOption.TopDirectoryOnly).Length>0 || Directory.GetFiles(root,"*.exe",SearchOption.TopDirectoryOnly).Length>0);
    }

    static void ScanRenPy(string root,List<TextEntry> list,Dictionary<string,string> map)
    {
        string game=Path.Combine(root,"game");
        if(!Directory.Exists(game)) return;
        var files=new List<string>();
        files.AddRange(Directory.GetFiles(game,"*.rpy",SearchOption.AllDirectories));
        files.AddRange(Directory.GetFiles(game,"*.rpym",SearchOption.AllDirectories));
        files.AddRange(Directory.GetFiles(game,"*.ks",SearchOption.AllDirectories));
        files.AddRange(Directory.GetFiles(game,"*.txt",SearchOption.AllDirectories));
        files.AddRange(Directory.GetFiles(game,"*.json",SearchOption.AllDirectories));
        string cache=Path.Combine(root,"codex_unpacked_cache");
        if(Directory.Exists(cache))
        {
            files.AddRange(Directory.GetFiles(cache,"*.rpy",SearchOption.AllDirectories));
            files.AddRange(Directory.GetFiles(cache,"*.rpym",SearchOption.AllDirectories));
            files.AddRange(Directory.GetFiles(cache,"*.ks",SearchOption.AllDirectories));
            files.AddRange(Directory.GetFiles(cache,"*.txt",SearchOption.AllDirectories));
            files.AddRange(Directory.GetFiles(cache,"*.json",SearchOption.AllDirectories));
        }
        foreach(var f in files.Where(f=>!SkipRenPyPath(f)).Take(3000))
        {
            string ext=Path.GetExtension(f).ToLowerInvariant();
            if(ext==".rpy" || ext==".rpym") ScanRenPyScript(root,f,list,map);
            else if(ext==".ks") ScanKagScript(root,f,list,map);
            else if(ext==".txt") ScanPlainText(root,f,list,map,"renpy-txt");
            else if(ext==".json") ScanRenPyJson(root,f,list,map);
        }
    }

    public static bool SkipRenPyPath(string f)
    {
        string p=f.Replace('/','\\').ToLowerInvariant();
        int tlIndex=p.IndexOf("\\tl\\",StringComparison.Ordinal);
        if(tlIndex>=0)
        {
            string tail=p.Substring(tlIndex+4);
            int slash=tail.IndexOf('\\');
            string language=slash>=0?tail.Substring(0,slash):tail;
            if(language!="mandarin"&&language!="schinese"&&language!="chinese"&&language!="zh"&&language!="zh_cn"&&language!="none") return true;
        }
        if(p.Contains("\\codex_unpacked\\")||p.Contains("\\cache\\")||p.Contains("\\saves\\")||p.Contains("\\audio\\")||p.Contains("\\gui\\")||p.Contains("\\images\\")||p.Contains("\\font\\")||p.Contains("\\custom_transitions\\")||p.Contains("\\python-packages\\")) return true;
        string n=Path.GetFileName(f).ToLowerInvariant();
        if(n=="log.txt"||n=="errors.txt"||n=="traceback.txt"||n=="codex_strings.rpy"||n=="codex_auto_language.rpy"||n=="menu.rpy"||n=="screens.rpy"||n=="gui.rpy"||n=="options.rpy"||n=="language.rpy"||n=="help.rpy"||n=="profilemenu.rpy"||n=="zemaxsave.rpy"||n.Contains("shader")||n.Contains("transition")||n.Contains("screen")||n.Contains("options")||n.Contains("build_info")||n.Contains("license")||n.Contains("script_version")) return true;
        return false;
    }

    static readonly Regex ReRenPyCodeLine = new Regex(@"^(?:define|default|image|init|python|screen|style|transform|play|stop|scene|show|hide|jump|call|label|return|import|from|\$|if\s+|elif\s+|while\s+|for\s+|class\s+|def\s+)\b", RegexOptions.Compiled);
    static readonly Regex ReLowerIdent = new Regex(@"^[a-z0-9_\-\./]+$", RegexOptions.Compiled);
    static readonly HashSet<string> CommonLowerDialogue = new HashSet<string>(new[] { "yes", "no", "ok", "okay", "hello", "hey", "hi", "sorry", "thanks", "wait", "stop", "please", "really", "what", "why", "who", "here", "there", "done", "help", "sure", "fine", "good", "bye" }, StringComparer.OrdinalIgnoreCase);

    static void ScanRenPyScript(string root,string f,List<TextEntry> list,Dictionary<string,string> map)
    {
        try
        {
            var lines=File.ReadAllLines(f,Encoding.UTF8);
            for(int i=0;i<lines.Length;i++)
            {
                string line=lines[i].Trim();
                if(line.Length==0 || line.StartsWith("#")) continue;
                var oldMatch=Regex.Match(line,"^old\\s+\"((?:\\\\.|[^\"])*)\"");
                if(oldMatch.Success){ AddText(root,f,"line/"+i,UnescapeRenPy(oldMatch.Groups[1].Value),list,map,"renpy-old"); continue; }
                if(line.StartsWith("new ")) continue;
                if(ReRenPyCodeLine.IsMatch(line) || line.StartsWith("$")) continue;
                foreach(Match m in Regex.Matches(line,"\"((?:\\\\.|[^\"])*)\""))
                {
                    string val = UnescapeRenPy(m.Groups[1].Value);
                    string tv = val.Trim();
                    if(ReLowerIdent.IsMatch(tv) && !CommonLowerDialogue.Contains(tv)) continue;
                    AddText(root,f,"line/"+i,val,list,map,"renpy");
                }
            }
        }
        catch{}
    }

    static void ScanKagScript(string root,string f,List<TextEntry> list,Dictionary<string,string> map)
    {
        try
        {
            string eol;
            Encoding enc = MainForm.DetectScriptEncoding(f, out eol);
            var lines = File.ReadAllText(f, enc).Replace("\r\n", "\n").Split('\n');
            for(int i=0;i<lines.Length;i++)
            {
                string line=lines[i].Trim();
                if(line.Length==0 || line.StartsWith("*") || line.StartsWith("@") || line.StartsWith(";") || line.StartsWith("#")) continue;
                if(line.StartsWith("[") && line.EndsWith("]") && !Regex.IsMatch(line, @"[^\x00-\x7F]")) continue;
                string stripped = Regex.Replace(line, @"\[[^\[\]]+\]", "").Trim();
                if(stripped.Length==0) continue;
                AddText(root,f,"line/"+i,line,list,map,"kag-ks");
            }
        }
        catch{}
    }

    static void ScanRenPyJson(string root,string f,List<TextEntry> list,Dictionary<string,string> map)
    {
        if(IsDictionaryLikeFile(f)) return;
        try{ var ser=new JavaScriptSerializer(); ser.MaxJsonLength=int.MaxValue; var obj=ser.DeserializeObject(File.ReadAllText(f,Encoding.UTF8)); Walk(obj,Rel(root,f),"$",list,map,"renpy-json"); }catch{}
    }

    static string UnescapeRenPy(string s){ return (s??"").Replace("\\\"","\"").Replace("\\n","\n").Replace("\\\\","\\"); }
    static void AddText(string root,string f,string path,string s,List<TextEntry> list,Dictionary<string,string> map,string kind){ if(ShouldTranslateText(s)){ string t; map.TryGetValue(s,out t); list.Add(Make(string.IsNullOrWhiteSpace(t)?"未译":"已译",Rel(root,f),path,s,t,kind)); } }

    static void Walk(object obj,string file,string path,List<TextEntry> list,Dictionary<string,string> map,string kind){ if(obj==null) return; var s=obj as string; if(s!=null){ if(ShouldTranslateText(s)){ string t; map.TryGetValue(s,out t); list.Add(Make(string.IsNullOrWhiteSpace(t)?"未译":"已译",file,path,s,t,kind)); } return; } var d=obj as Dictionary<string,object>; if(d!=null){ foreach(var kv in d) Walk(kv.Value,file,path+"/"+kv.Key,list,map,kind); return; } var a=obj as object[]; if(a!=null){ for(int i=0;i<a.Length;i++) Walk(a[i],file,path+"/"+i,list,map,kind); } }
    static void ScanCsv(string root,string f,List<TextEntry> list,Dictionary<string,string> map){ try{ var lines=File.ReadAllLines(f,Encoding.UTF8); for(int r=0;r<lines.Length;r++){ var cells=lines[r].Split(','); for(int c=0;c<cells.Length;c++){ string s=cells[c].Trim().Trim('"'); if(ShouldTranslateText(s)){ string t; map.TryGetValue(s,out t); list.Add(Make(string.IsNullOrWhiteSpace(t)?"未译":"已译",Rel(root,f),"row/"+r+"/col/"+c,s,t,"csv")); } } } }catch{} }
    static void ScanPlainText(string root,string f,List<TextEntry> list,Dictionary<string,string> map,string kind)
    {
        if(IsDictionaryLikeFile(f) || SkipRenPyPath(f)) return;
        try
        {
            var lines=File.ReadAllLines(f,Encoding.UTF8);
            for(int i=0;i<lines.Length;i++)
            {
                string raw=lines[i].Trim();
                if(raw.Length==0) continue;
                string k, v;
                if(XUnityCodec.TrySplitPair(raw, out k, out v))
                {
                    if(!string.IsNullOrWhiteSpace(v) && v != k)
                    {
                        if(!map.ContainsKey(k)) map[k] = v;
                        if(ShouldTranslateText(k)) list.Add(Make("已译", Rel(root, f), "line/" + i, k, v, kind));
                        continue;
                    }
                    raw = k;
                }
                if(ShouldTranslateText(raw))
                {
                    string t;
                    map.TryGetValue(raw, out t);
                    list.Add(Make(string.IsNullOrWhiteSpace(t) ? "未译" : "已译", Rel(root, f), "line/" + i, raw, t, kind));
                }
            }
        }
        catch{}
    }



    static void ScanBinaryCandidates(string root,List<TextEntry> list,Dictionary<string,string> map)
    {
        if(!Directory.Exists(root)) return;
        int added=0;
        foreach(var f in Directory.GetFiles(root,"*.*",SearchOption.TopDirectoryOnly).Where(f=>f.EndsWith(".dat",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".bin",StringComparison.OrdinalIgnoreCase)).OrderBy(f=>new FileInfo(f).Length))
        {
            var info=new FileInfo(f);
            if(info.Length<=0 || info.Length>32L*1024*1024) continue;
            added+=ScanBinarySjis(root,f,list,map,Math.Max(0,500-added));
            if(added>=500) break;
            added+=ScanBinaryUtf16(root,f,false,list,map,Math.Max(0,500-added));
            if(added>=500) break;
        }
    }

    static int ScanBinarySjis(string root,string f,List<TextEntry> list,Dictionary<string,string> map,int limit)
    {
        if(limit<=0) return 0;
        try
        {
            byte[] b=File.ReadAllBytes(f); var enc=Encoding.GetEncoding(932); int added=0;
            for(int i=0;i<b.Length && added<limit;i++)
            {
                int start=i; var bytes=new List<byte>();
                while(i<b.Length)
                {
                    byte x=b[i];
                    if(x==0) break;
                    if(x>=0x20 && x<=0x7e){ bytes.Add(x); i++; continue; }
                    if(i+1<b.Length && ((x>=0x81&&x<=0x9f)||(x>=0xe0&&x<=0xfc))){ bytes.Add(x); bytes.Add(b[i+1]); i+=2; continue; }
                    if(x>=0xa1&&x<=0xdf){ bytes.Add(x); i++; continue; }
                    break;
                }
                if(bytes.Count>=6)
                {
                    string t; string text=enc.GetString(bytes.ToArray()).Trim();
                    if(IsPlausibleBinaryText(text)){ map.TryGetValue(text,out t); list.Add(Make(string.IsNullOrWhiteSpace(t)?"未译":"已译",Rel(root,f),"bin-sjis/"+start+"/"+bytes.Count,text,t,"bin-sjis")); added++; }
                }
            }
            return added;
        }
        catch{ return 0; }
    }

    static int ScanBinaryUtf16(string root,string f,bool be,List<TextEntry> list,Dictionary<string,string> map,int limit)
    {
        if(limit<=0) return 0;
        try
        {
            byte[] b=File.ReadAllBytes(f); int added=0;
            for(int i=0;i+1<b.Length && added<limit;i+=2)
            {
                int start=i; var sb=new StringBuilder();
                while(i+1<b.Length)
                {
                    int code=be?(b[i]<<8|b[i+1]):(b[i]|(b[i+1]<<8));
                    if(code==0) break;
                    char c=(char)code;
                    if(IsBinaryChar(c)){ sb.Append(c); i+=2; continue; }
                    break;
                }
                if(sb.Length>=3)
                {
                    string t; string text=sb.ToString().Trim(); int byteLen=sb.Length*2;
                    if(IsPlausibleBinaryText(text)){ map.TryGetValue(text,out t); list.Add(Make(string.IsNullOrWhiteSpace(t)?"未译":"已译",Rel(root,f),(be?"bin-u16be/":"bin-u16le/")+start+"/"+byteLen,text,t,be?"bin-u16be":"bin-u16le")); added++; }
                }
            }
            return added;
        }
        catch{ return 0; }
    }

    static bool IsBinaryChar(char c){ return char.IsLetterOrDigit(c)||char.IsWhiteSpace(c)||"。、！？ー々「」『』（）()[]【】.,!?+-/:;_".IndexOf(c)>=0; }
    static bool IsPlausibleBinaryText(string s)
    {
        if(!ShouldTranslateText(s)) return false;
        int kana=0,cjk=0,bad=0;
        foreach(char c in s){ if((c>=0x3040&&c<=0x30ff)||(c>=0x31f0&&c<=0x31ff)) kana++; else if(c>=0x4e00&&c<=0x9fff) cjk++; else if(char.IsControl(c)) bad++; }
        if(bad>0) return false;
        if(kana>=2) return true;
        if(cjk>=2 && s.Length<=80) return true;
        return false;
    }

    public static List<string> ReadRedirectFolders(string root)
    {
        var result=new List<string>();
        if(!Directory.Exists(root)) return result;
        foreach(var ini in Directory.GetFiles(root,"*.ini",SearchOption.TopDirectoryOnly))
        {
            try
            {
                foreach(var line in File.ReadAllLines(ini,Encoding.Default))
                {
                    var s=line.Trim();
                    if(!s.StartsWith("RedirectFolder=",StringComparison.OrdinalIgnoreCase)) continue;
                    var name=s.Substring("RedirectFolder=".Length).Trim().Trim('"');
                    if(name.Length==0) continue;
                    var dir=Path.Combine(root,name);
                    if(Directory.Exists(dir)) result.Add(dir);
                }
            }
            catch{}
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string DescribeProject(string root)
    {
        if(!Directory.Exists(root)) return "";
        bool hasDts=File.Exists(Path.Combine(root,"data.dts"));
        bool hasWww=Directory.Exists(Path.Combine(root,"www","data")) || Directory.Exists(Path.Combine(root,"www"));
        bool hasRenPy=IsRenPyRoot(root);
        bool hasArc=Directory.GetFiles(root,"Arc*.dat",SearchOption.TopDirectoryOnly).Length>0;
        var redirects=ReadRedirectFolders(root);
        if(hasWww) return "识别到 RPG Maker MV/MZ 目录。";
        if(hasDts) return "识别到 SRPG Studio：优先安全写回 data.dts，写不进时用 SRPGHook/OCR。";
        if(hasRenPy){ string game=Path.Combine(root,"game"); bool hasRpa=File.Exists(Path.Combine(game,"archive.rpa")); bool hasScript=Directory.GetFiles(game,"*.rpy",SearchOption.AllDirectories).Any(f=>!SkipRenPyPath(f)); return hasRpa&&!hasScript?"识别到 RenPy：会自动尝试解包 archive.rpa 的文本脚本，并跳过 cache/log；若仍扫不到主线对白，再使用 OCR/Hook。":"识别到 RenPy：扫描 game/tl 与可读脚本，写回会生成 tl/schinese。"; }
        if(hasArc && redirects.Count>0) return "识别到 Arc*.dat + 文件重定向补丁：已纳入重定向目录 "+string.Join(",",redirects.Select(Path.GetFileName).ToArray())+"；若仍为 0，说明正文在封包 DAT 内，不是明文 JSON。";
        if(hasArc) return "识别到 Arc*.dat 封包：普通 JSON 写回不适用，建议使用现有补丁 EXE、专用解包或运行时 OCR/SRPGHook。";
        return "";
    }

    static TextEntry Make(string st,string file,string path,string o,string tr,string k){ return new TextEntry{Status=st,File=file,Path=path,Original=o,Translation=tr,Kind=k}; }
    public static string Rel(string root,string f){ if(f.StartsWith(root,StringComparison.OrdinalIgnoreCase)) return f.Substring(root.Length).TrimStart('\\','/'); return f; }
    public static bool IsDictionaryLikeFile(string f){ string n=Path.GetFileName(f).ToLowerInvariant(); return n.Contains("autotranslator") || n.Contains("translate") || n.Contains("translation") || n.Contains("codex_translate") || n.Contains("dict") || n.Contains("翻译") || n.Contains("译文"); }
    public static IEnumerable<string> EnumerateGameJsonFiles(string root){ if(!Directory.Exists(root)) yield break; foreach(var dir in RpgText.Dirs(root))foreach(var f in Directory.GetFiles(dir,"*.json")){ string lower=f.ToLowerInvariant(); if(lower.Contains("node_modules")||lower.Contains("package.json")) continue; if(IsDictionaryLikeFile(f)) continue; yield return f; } }
    public static bool ShouldTranslateText(string s)
    {
        if(string.IsNullOrWhiteSpace(s)) return false;
        s=s.Trim();
        if(s.Length<2||s.Length>900) return false;
        string lower=s.ToLowerInvariant();
        if(IsResourceLikeText(lower)) return false;
        if(lower.Contains("renpy.")||lower.StartsWith("vendor:")||lower.StartsWith("renderer:")) return false;
        int kana=0,cjk=0,latin=0;
        foreach(char c in s)
        {
            if((c>=0x3041&&c<=0x3096)||(c>=0x30a1&&c<=0x30fa)||(c>=0x31f0&&c<=0x31ff)) kana++;
            else if(c>=0x4e00&&c<=0x9fff) cjk++;
            else if((c>='A'&&c<='Z')||(c>='a'&&c<='z')) latin++;
        }
        if(kana>0) return true;
        if(cjk>0) return false;
        if(latin>0)
        {
            if(Regex.IsMatch(lower,@"^(true|false|null|none|undefined|nan|inf)$")) return false;
            bool technicalToken=!Regex.IsMatch(s,@"\s")&&Regex.IsMatch(s,@"^[A-Za-z_][A-Za-z0-9_./:\\-]*$")&&Regex.IsMatch(s,@"[0-9_/:\\]");
            if(technicalToken) return false;
            return true;
        }
        return false;
    }
    public static bool IsResourceLikeTextPublic(string text){ return IsResourceLikeText((text??"").ToLowerInvariant()); }
    static bool IsResourceLikeText(string lower)
    {
        if(string.IsNullOrWhiteSpace(lower)) return false;
        string x=lower.Trim().Trim('\"','\'');
        string[] exts={".png",".jpg",".jpeg",".webp",".webm",".mp4",".m4v",".mov",".avi",".ogg",".wav",".mp3",".flac",".opus",".json",".rpy",".rpyc",".ttf",".otf"};
        foreach(string ext in exts) if(x.EndsWith(ext) || x.Contains(ext+"?")) return true;
        if((x.StartsWith("video/")||x.StartsWith("videos/")||x.StartsWith("audio/")||x.StartsWith("images/")||x.StartsWith("image/")||x.StartsWith("gui/")||x.StartsWith("font/")||x.StartsWith("fonts/")||x.StartsWith("字体/")) && (x.Contains("/")||x.Contains("\\"))) return true;
        if((x.Contains("/")||x.Contains("\\")) && exts.Any(ext=>x.Contains(ext))) return true;
        return false;
    }
}

class OverlayForm : Form
{
    Label title=new Label(); Label body=new Label();
    public OverlayForm(){ FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true; BackColor=Color.FromArgb(12,14,18); Opacity=0.88; title.Text="游戏译文"; title.SetBounds(16,10,220,24); title.ForeColor=Color.FromArgb(110,255,190); title.Font=new Font("Microsoft YaHei UI",10F,FontStyle.Bold); Controls.Add(title); body.SetBounds(16,38,720,88); body.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right|AnchorStyles.Bottom; body.ForeColor=Color.White; body.Font=new Font("Microsoft YaHei UI",15F,FontStyle.Bold); body.AutoEllipsis=true; Controls.Add(body); }
    protected override CreateParams CreateParams{ get{ var cp=base.CreateParams; cp.ExStyle|=0x20|0x80; return cp; } }
    public void SetText(string raw,string translated){ bool hit=!string.IsNullOrWhiteSpace(translated); title.Text=hit?"游戏译文":"识别原文（未命中字典）"; title.ForeColor=hit?Color.FromArgb(110,255,190):Color.FromArgb(255,190,90); body.Text=hit?translated.Trim():raw.Trim(); }
}

static class AiRetranslate
{
    // 断点日志里每个键「最后一次写入」的来源；google = 老版机翻
    public static Dictionary<string, string> LoadLastProviders(string root, bool isUnity)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        string path = ResumeJournal.JournalPath(root, isUnity);
        if (!File.Exists(path)) return map;
        try
        {
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 3) continue;
                string k = XUnityCodec.Unescape(parts[0]);
                if (string.IsNullOrWhiteSpace(k)) continue;
                map[k] = parts[2].Trim();
            }
        }
        catch { }
        return map;
    }

    public static HashSet<string> LegacyGoogleKeys(string root, bool isUnity)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kv in LoadLastProviders(root, isUnity))
            if (string.Equals(kv.Value, "google", StringComparison.OrdinalIgnoreCase)) set.Add(kv.Key);
        return set;
    }

    // 强制重译：把目标键从词典里摘掉，交给与「一键汉化」相同的管线重翻；
    // 翻完后把没成功的键补回旧值，保证词典不出现空洞。
    public static BatchRunProgress Run(string root, bool isUnity, List<TextEntry> entries,
        Dictionary<string, string> dict, Dictionary<string, string> reviewMap, TranslatorConfig cfg,
        IEnumerable<string> forceKeys, Func<bool> isCancelled, Action<BatchRunProgress> onProgress, out int restored)
    {
        restored = 0;
        var force = new HashSet<string>(forceKeys, StringComparer.Ordinal);
        var dictRun = new Dictionary<string, string>(dict, StringComparer.Ordinal);
        var revRun = new Dictionary<string, string>(reviewMap, StringComparer.Ordinal);
        var old = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var k in force)
        {
            string v;
            if (dictRun.TryGetValue(k, out v)) { old[k] = v; dictRun.Remove(k); }
            revRun.Remove(k);
        }

        var runEntries = entries.Where(e => e != null && force.Contains(e.Original)).ToList();
        var prog = Translator10.RunResumableTranslation(root, isUnity, runEntries, dictRun, revRun, cfg, isCancelled, onProgress);

        foreach (var kv in old)
            if (!dictRun.ContainsKey(kv.Key)) { dictRun[kv.Key] = kv.Value; restored++; }

        foreach (var kv in dictRun) dict[kv.Key] = kv.Value;
        reviewMap.Clear();
        foreach (var kv in revRun) reviewMap[kv.Key] = kv.Value;

        if (isUnity) { try { Nani.Save(root, dict); } catch { } }
        return prog;
    }

    // 同步本地资料库（全局缓存）里已存在的同名键
    public static int PatchGlobalLibrary(IEnumerable<KeyValuePair<string, string>> pairs)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexHanhua", "translation_cache.json");
        if (!File.Exists(path)) return 0;
        var ser = new JavaScriptSerializer(); ser.MaxJsonLength = int.MaxValue;
        var raw = ser.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
        if (raw == null) return 0;
        int n = 0;
        foreach (var kv in pairs)
        {
            if (string.IsNullOrEmpty(kv.Key)) continue;
            if (raw.ContainsKey(kv.Key)) { raw[kv.Key] = kv.Value; n++; }
        }
        if (n > 0)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, ser.Serialize(raw), new UTF8Encoding(false));
            File.Replace(tmp, path, null);
        }
        return n;
    }
}

static class AiRetranslateCli
{
    // 无界面模式：Hanhua10_Studio5.exe --retranslate <项目目录> [legacy|all] [--limit N]
    public static int Run(string[] args)
    {
        string root = args.Length >= 2 ? args[1] : "";
        string scope = args.Length >= 3 ? args[2] : "legacy";
        int limit = 0;
        for (int i = 3; i < args.Length; i++)
            if (args[i] == "--limit" && i + 1 < args.Length) int.TryParse(args[i + 1], out limit);

        string logPath = Path.Combine(Environment.CurrentDirectory, "outputs", "retranslate_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log");
        try { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); } catch { }
        Action<string> log = delegate(string m)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + " " + m;
            try { File.AppendAllText(logPath, line + Environment.NewLine, new UTF8Encoding(false)); } catch { }
            try { Console.WriteLine(line); } catch { }
        };

        try
        {
            if (!Directory.Exists(root)) { log("目录不存在：" + root); return 2; }
            bool isUnity = Unity10.Is(root);
            log("项目：" + root + " · Unity=" + isUnity + " · 范围=" + scope + (limit > 0 ? (" · 限制=" + limit) : ""));

            var cfg = TranslatorConfig.Load();
            // 无界面模式下兜底通知默认无处可去（窗体才绑定 AddLog），这里接到日志，否则云端/本地失败全是静默的。
            Translator10.FallbackNotice = delegate(string m) { log("兜底：" + m); };
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var review = new Dictionary<string, string>(StringComparer.Ordinal);
            var ser = new JavaScriptSerializer(); ser.MaxJsonLength = int.MaxValue;
            string global = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexHanhua", "translation_cache.json");
            Func<bool> never = delegate { return false; };
            List<TextEntry> entries = isUnity ? Nani.Scan(root, never) : ProjectScanner.Scan(root, dict, never);
            log("已扫描条目 " + entries.Count + " 条");
            var entryKeySet = new HashSet<string>(entries.Select(x => x.Original), StringComparer.Ordinal);

            foreach (string f in new[] { global, Path.Combine(root, "AutoTranslatorDict.json") })
            {
                if (!File.Exists(f)) continue;
                try
                {
                    var src = ser.Deserialize<Dictionary<string, string>>(File.ReadAllText(f, Encoding.UTF8));
                    if (src == null) continue;
                    foreach (var kv in src)
                    {
                        if (isUnity && !entryKeySet.Contains(kv.Key)) continue;
                        if (!isUnity || Nani.Pair(kv.Key, kv.Value)) dict[kv.Key] = kv.Value;
                    }
                }
                catch (Exception ex) { log("跳过不可读缓存 " + Path.GetFileName(f) + "：" + ex.Message); }
            }
            if (isUnity) Nani.Load(root, dict, entryKeySet);
            ResumeJournal.ReplayInto(root, isUnity, dict, review);
            log("已加载译文 " + dict.Count + " 条");

            var legacy = AiRetranslate.LegacyGoogleKeys(root, isUnity);
            var forceKeys = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in entries)
            {
                if (e == null || string.IsNullOrWhiteSpace(e.Original)) continue;
                if (!dict.ContainsKey(e.Original)) continue;
                if (scope != "all" && !legacy.Contains(e.Original)) continue;
                if (!seen.Add(e.Original)) continue;
                forceKeys.Add(e.Original);
            }
            log("老版机翻键共 " + legacy.Count + " 个，本项目待重译 " + forceKeys.Count + " 条");
            if (limit > 0 && forceKeys.Count > limit) forceKeys = forceKeys.Take(limit).ToList();
            if (forceKeys.Count == 0) { log("没有需要重译的条目。"); return 0; }

            var before = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var k in forceKeys) before[k] = dict[k];

            DateTime lastLog = DateTime.MinValue;
            int restored = 0;
            var run = AiRetranslate.Run(root, isUnity, entries, dict, review, cfg, forceKeys, never,
                delegate(BatchRunProgress p)
                {
                    if ((DateTime.UtcNow - lastLog).TotalSeconds < 5) return;
                    lastLog = DateTime.UtcNow;
                    log("进度 " + p.SessionDone + "/" + p.TotalUnique + " · 成功 " + p.SessionOk + " · 失败 " + p.SessionFail + " · [" + (p.CurrentScene ?? "") + "]");
                }, out restored);

            var changed = new List<KeyValuePair<string, string>>();
            foreach (var kv in dict)
            {
                string old;
                if (before.TryGetValue(kv.Key, out old) && !string.Equals(old, kv.Value, StringComparison.Ordinal)) changed.Add(kv);
            }
            int libPatched = AiRetranslate.PatchGlobalLibrary(changed);
            log("完成：成功 " + run.SessionOk + " 条，失败 " + run.SessionFail + " 条，保留原译 " + restored + " 条；实际变化 " + changed.Count + " 条；同步本地资料库 " + libPatched + " 条");
            if (!string.IsNullOrWhiteSpace(run.LastError)) log("接口提示：" + run.LastError);
            log("日志文件：" + logPath);
            return 0;
        }
        catch (Exception ex) { log("异常：" + ex.Message); return 1; }
    }
}

static class SelfTest
{
    public static int Run(string[] args)
    {
        string report=Path.Combine(Environment.CurrentDirectory,"outputs","selftest_7_0.txt");
        try
        {
            string root=Path.Combine(Environment.CurrentDirectory,"outputs","selftest_7_0_game");
            if(Directory.Exists(root)) Directory.Delete(root,true);
            Directory.CreateDirectory(Path.Combine(root,"www","data"));
            string actors=Path.Combine(root,"www","data","Actors.json");
            File.WriteAllText(actors,"[{\"name\":\"ユウト\",\"profile\":\"異界に通じているって聞いたことがありますから、もっと\"}]",new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(root,"AutoTranslatorDict.json"),"{\"ユウト\":\"尤特\",\"異界に通じているって聞いたことがありますから、もっと\":\"我听说这里通往异界，所以想更仔细看看。\"}",new UTF8Encoding(false));
            var map=new Dictionary<string,string>();
            map["ユウト"]="尤特";
            map["異界に通じているって聞いたことがありますから、もっと"]="我听说这里通往异界，所以想更仔细看看。";
            var list=ProjectScanner.Scan(root,map);
            bool noDictSource=!list.Any(e=>e.File.IndexOf("AutoTranslator",StringComparison.OrdinalIgnoreCase)>=0);
            var logs=new List<string>();
            int changed=JsonWriteBackUtil.WriteBackJsonFiles(root,new string[0],map,s=>logs.Add(s));
            string after=File.ReadAllText(actors,Encoding.UTF8);
            string probe=Path.Combine(root,"roundtrip","data");
            Directory.CreateDirectory(probe);
            File.WriteAllText(Path.Combine(probe,"Actors.json"),"[]");
            string probeFile=Path.Combine(probe,"System.json");
            File.WriteAllText(probeFile,"{}",Encoding.UTF8);
            byte[] originalProbe=File.ReadAllBytes(probeFile);
            foreach(var v in new[]{"one","two"}){
                RpgText.Commit(probeFile,v,RpgText.Snapshot(root,probeFile));
            }
            File.AppendAllText(probeFile,"external");
            bool stopped=false;
            try{RpgText.Uninstall(Path.GetDirectoryName(probe));}catch(IOException){stopped=true;}
            if(!stopped||File.ReadAllText(probeFile)!="twoexternal")throw new Exception("RPG external edit guard");
            File.WriteAllText(probeFile,"two");
            if(RpgText.Uninstall(Path.GetDirectoryName(probe))!=1||!File.ReadAllBytes(probeFile).SequenceEqual(originalProbe)||Directory.GetFiles(probe,"*.bak_codex*").Length!=0)throw new Exception("RPG restore");
            string nested=Path.Combine(root,"ordinary","locale");
            Directory.CreateDirectory(nested);
            string generic=Path.Combine(nested,"dialog.json");
            File.WriteAllText(generic,"{\"line\":\"ユウト\"}",Encoding.UTF8);
            var prior=File.ReadAllBytes(generic);
            string parent=Path.GetDirectoryName(nested);
            if(JsonWriteBackUtil.WriteBackJsonFiles(parent,new[]{generic},map,s=>{})!=1||!File.ReadAllText(generic).Contains("尤特"))throw new Exception("ordinary write");
            string backup=generic+".bak_codex_original";
            var sealedState=File.ReadAllBytes(backup+".state");
            File.AppendAllText(backup+".state","!");
            bool caught=false;
            try{RpgText.Uninstall(parent);}catch(IOException){caught=true;}
            if(!caught)throw new Exception("state edit");
            File.WriteAllBytes(backup+".state",sealedState);
            if(RpgText.Uninstall(parent)!=1||!File.ReadAllBytes(generic).SequenceEqual(prior))throw new Exception("ordinary restore");
            File.WriteAllBytes(backup+".state",sealedState);
            if(RpgText.Uninstall(parent)!=0||File.Exists(backup+".state"))throw new Exception("interrupted cleanup");
            File.Copy(generic,backup);
            if(RpgText.Uninstall(parent)!=0||File.Exists(backup))throw new Exception("legacy cleanup");
            string stale=RpgText.Snapshot(parent,generic);
            File.AppendAllText(generic," ");
            caught=false;
            try{RpgText.Commit(generic,"{}",stale);}catch(IOException){caught=true;}
            if(!caught||File.Exists(backup))throw new Exception("stale read");
            string pluginDir=Path.Combine(Path.GetDirectoryName(probe),"js");
            Directory.CreateDirectory(pluginDir);
            string legacyPlugin=Path.Combine(pluginDir,"plugins.js");
            File.WriteAllText(legacyPlugin,"// base\n// Hanhua 10.2 menu begin\nold\n// Hanhua 10.2 menu end\n");
            caught=false;
            try{RpgText.Uninstall(Path.GetDirectoryName(probe));}catch(IOException){caught=true;}
            if(!caught||!File.ReadAllText(legacyPlugin).Contains("begin"))throw new Exception("unverified menu");
            File.WriteAllText(legacyPlugin+".bak_codex_"+Guid.NewGuid().ToString("N"),"// base");
            if(RpgText.Uninstall(Path.GetDirectoryName(probe))!=1||File.ReadAllText(legacyPlugin)!="// base")throw new Exception("legacy recovery");
            var sample=new JavaScriptSerializer().DeserializeObject(@"[{""name"":""Hero"",""characterName"":""Hero"",""faceName"":""Hero"",""note"":""Hero""}]");
            RpgText.Visit(sample,"Actors.json","$",(p,s)=>"勇者");
            var row=(Dictionary<string,object>)((object[])sample)[0];
            if((string)row["name"]!="勇者"||(string)row["characterName"]!="Hero"||(string)row["faceName"]!="Hero"||(string)row["note"]!="Hero")throw new Exception("RPG resource collision");
            var ev=new JavaScriptSerializer().DeserializeObject(@"[{""code"":231,""parameters"":[1,""Hero""]},{""code"":355,""parameters"":[""Hero""]},{""code"":401,""parameters"":[""Hero""]}]");
            int slots=0;
            RpgText.Visit(ev,"Map001.json","$",(p,s)=>{slots++;return s;});
            if(slots!=1||RpgText.HasWords(@"<center>\c[23]\v[64]")||RpgText.Safe(@"Hero\FS[25]","勇者")||RpgText.Safe("Hello %1","你好"))throw new Exception("RPG command guard");
            File.WriteAllText(report,
                "scan="+list.Count+Environment.NewLine+
                "noDictSource="+noDictSource+Environment.NewLine+
                "changed="+changed+Environment.NewLine+
                "logs="+string.Join(" | ",logs.ToArray())+Environment.NewLine+
                after,Encoding.UTF8);
            string arcRoot=Path.Combine(Environment.CurrentDirectory,"outputs","selftest_6_9_arc");
            if(Directory.Exists(arcRoot)) Directory.Delete(arcRoot,true);
            Directory.CreateDirectory(Path.Combine(arcRoot,"AsahinaMafuyu"));
            File.WriteAllText(Path.Combine(arcRoot,"AsahinaMafuyu.ini"),"[File]"+Environment.NewLine+"RedirectFolder=AsahinaMafuyu",Encoding.Default);
            File.WriteAllBytes(Path.Combine(arcRoot,"Arc00.dat"),new byte[]{1,2,3});
            string arcNote=ProjectScanner.DescribeProject(arcRoot);
            File.AppendAllText(report,Environment.NewLine+"arcNote="+arcNote,Encoding.UTF8);
            string renRoot=Path.Combine(Environment.CurrentDirectory,"outputs","selftest_7_0_renpy");
            if(Directory.Exists(renRoot)) Directory.Delete(renRoot,true);
            Directory.CreateDirectory(Path.Combine(renRoot,"game","cache"));
            Directory.CreateDirectory(Path.Combine(renRoot,"game","tl","None"));
            Directory.CreateDirectory(Path.Combine(renRoot,"renpy"));
            File.WriteAllText(Path.Combine(renRoot,"Astreon.py"),"# marker",Encoding.UTF8);
            File.WriteAllText(Path.Combine(renRoot,"game","cache","shaders.txt"),"Vendor: NVIDIA Corporation"+Environment.NewLine+"renpy.alpha renpy.geometry",Encoding.UTF8);
            File.WriteAllText(Path.Combine(renRoot,"game","tl","None","common.rpym"),"translate None strings:"+Environment.NewLine+"    old \"Self-voicing disabled.\""+Environment.NewLine+"    new \"Self-voicing disabled.\"",Encoding.UTF8);
            var renList=ProjectScanner.Scan(renRoot,new Dictionary<string,string>());
            bool renHasOld=renList.Any(e=>e.Original=="Self-voicing disabled.");
            bool renSkippedCache=!renList.Any(e=>e.Original.Contains("NVIDIA")||e.Original.Contains("renpy.alpha"));
            File.AppendAllText(report,Environment.NewLine+"renpyCount="+renList.Count+Environment.NewLine+"renHasOld="+renHasOld+Environment.NewLine+"renSkippedCache="+renSkippedCache,Encoding.UTF8);

            // Test 4: Synthetic Naninovel binary buffer (context, duplicate locations, rich text & vars)
            byte[] synthBuf = BuildSyntheticNaniAsset();
            var naniEntries = Nani.ScanBufferForTest(synthBuf);
            bool naniDupOk = naniEntries.Any(e => e.Original == "いまだ！" && e.OccurrenceCount == 2 && e.AllLocations.Contains("story_010#1") && e.AllLocations.Contains("story_010#4"));
            bool naniMarkupOk = naniEntries.Any(e => e.Original.Contains("<color=#ff0000>") && e.Status == "待译");
            bool naniCtxOk = naniEntries.Any(e => e.Original == "そっちに行ったよ！" && !string.IsNullOrEmpty(e.Context));

            // Test 5: Placeholder protection + Glossary + Binary-split alignment on corrupted batch
            var glossary = new Dictionary<string, string> { { "アリス", "爱丽丝" } };
            var batchItems = new List<TranslationBatchItem>
            {
                new TranslationBatchItem { Original = "<color=#fff>アリス</color>、いまだ！", Scene = "s1" },
                new TranslationBatchItem { Original = "{player}、そっちに行ったよ！\n急いで！", Scene = "s1" },
                new TranslationBatchItem { Original = "準備はできた？", Scene = "s1" },
                new TranslationBatchItem { Original = "さあ、行こう。", Scene = "s1" }
            };
            int calls = 0;
            var aligned = Translator10.TranslateBatchWithBisect(batchItems, glossary, (lines, sc) =>
            {
                calls++;
                if (lines.Count >= 4) return "BROKEN_RESPONSE_WITHOUT_ANCHORS";
                var sb = new StringBuilder();
                for (int i = 0; i < lines.Count; i++)
                {
                    string l = lines[i];
                    l = l.Replace("いまだ！", "就是现在！").Replace("そっちに行ったよ！", "往你那边去了！").Replace("急いで！", "快点！").Replace("準備はできた？", "准备好了吗？").Replace("さあ、行こう。", "走吧。").Replace("、", "，");
                    sb.AppendLine(l);
                }
                return sb.ToString();
            }, null);
            bool bisectOk = aligned.Count == 4
                && aligned["<color=#fff>アリス</color>、いまだ！"].Item1.Contains("<color=#fff>爱丽丝</color>")
                && aligned["{player}、そっちに行ったよ！\n急いで！"].Item1.Contains("{player}")
                && aligned["{player}、そっちに行ったよ！\n急いで！"].Item1.Contains("\n")
                && calls >= 3;

            // Test 6: Crash-safe resume (simulate hard exit at 1/3, reload from disk, skip completed 1/3)
            string resRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_1_resume");
            if (Directory.Exists(resRoot)) Directory.Delete(resRoot, true);
            Directory.CreateDirectory(resRoot);
            var resumeEntries = new List<TextEntry>();
            for (int i = 1; i <= 12; i++)
                resumeEntries.Add(new TextEntry { File = "sc1", Path = i.ToString(), Original = "テスト対話その" + i + "です。", Kind = "nani", Status = "待译" });
            var cfgTest = new TranslatorConfig { BatchMaxItems = 4, BatchMaxChars = 2000, MaxConcurrency = 1, RequestDelayMs = 0, AutoUseGlossary = false };
            var dictRun1 = new Dictionary<string, string>(StringComparer.Ordinal);
            var revRun1 = new Dictionary<string, string>(StringComparer.Ordinal);
            int run1Batches = 0;
            bool stopRun1 = false;
            Translator10.RunResumableTranslation(resRoot, true, resumeEntries, dictRun1, revRun1, cfgTest, () => stopRun1, p =>
            {
                run1Batches++;
                if (p.SessionOk >= 4) stopRun1 = true; // Simulate hard exit after 1/3 (4/12)
            }, (lines, sc) => string.Join("\n", lines.Select(l => l.Replace("テスト対話その", "测试对白第").Replace("です。", "句。")).ToArray()));

            // Simulate fresh app restart: empty memory, reload only from disk journal + story dict
            var dictRun2 = new Dictionary<string, string>(StringComparer.Ordinal);
            var revRun2 = new Dictionary<string, string>(StringComparer.Ordinal);
            Nani.Load(resRoot, dictRun2);
            ResumeJournal.ReplayInto(resRoot, true, dictRun2, revRun2);
            int recoveredBeforeRun2 = dictRun2.Count;
            int run2SentLines = 0;
            var run2Prog = Translator10.RunResumableTranslation(resRoot, true, resumeEntries, dictRun2, revRun2, cfgTest, () => false, null, (lines, sc) =>
            {
                run2SentLines += lines.Count;
                return string.Join("\n", lines.Select(l => l.Replace("テスト対話その", "测试对白第").Replace("です。", "句。")).ToArray());
            });
            bool resumeSkipOk = recoveredBeforeRun2 == 4 && run2SentLines == 8 && dictRun2.Count == 12 && run2Prog.PreviouslyDone == 4 && run2Prog.SessionOk == 8;

            // Test 7 & 8: Unity Mono x64 install, coexist, config check, log diagnostics, and ASCII proxy launch
            string nonAsciiRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_1_【测试】&Game");
            string proxyBase = Path.Combine(Path.GetTempPath(), "Hanhua10_ProxyTest_" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(proxyBase)) { foreach (var d in Directory.GetDirectories(proxyBase)) Unity10.CleanupProxyDir(d); Directory.Delete(proxyBase, true); }
            if (Directory.Exists(nonAsciiRoot)) Directory.Delete(nonAsciiRoot, true);
            Directory.CreateDirectory(Path.Combine(nonAsciiRoot, "テストゲーム_Data", "Managed"));
            Directory.CreateDirectory(Path.Combine(nonAsciiRoot, "MonoBleedingEdge"));
            File.WriteAllBytes(Path.Combine(nonAsciiRoot, "UnityPlayer.dll"), new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(Path.Combine(nonAsciiRoot, "テストゲーム.exe"), BuildMinimalPeX64());
            File.WriteAllBytes(Path.Combine(nonAsciiRoot, "テストゲーム_Data", "Managed", "Elringus.Naninovel.Runtime.dll"), new byte[] { 0 });

            string installMsg = Unity10.Change(nonAsciiRoot, false, dictRun2);
            string iniText = File.ReadAllText(Path.Combine(nonAsciiRoot, "BepInEx", "config", "AutoTranslatorConfig.ini"), Encoding.UTF8);
            string bepText = File.ReadAllText(Path.Combine(nonAsciiRoot, "BepInEx", "config", "BepInEx.cfg"), Encoding.UTF8);
            bool unityCfgOk = iniText.Contains("FallbackFontTextMeshPro=") && iniText.Contains("MaxCharactersPerTranslation=400") && iniText.Contains("IgnoreVirtualTextSetterCallingRules=True") && bepText.Contains("HideManagerGameObject=true");

            // Simulate LogOutput.log with get_code_base error and verify diagnostics
            File.WriteAllText(Path.Combine(nonAsciiRoot, "BepInEx", "LogOutput.log"),
                "[Info   :   BepInEx] Loading [XUnity.AutoTranslator 5.6.4]\r\n[Error  : HarmonyX] System.ExecutionEngineException: String conversion error at RuntimeAssembly.get_code_base\r\n[Warning:XUnity] Could not hook TMP_Text_SetCharArray\r\n", Encoding.UTF8);
            var diag = Unity10.Diagnose(nonAsciiRoot);
            bool diagOk = diag.IsUnity && diag.IsMonoX64 && diag.IsNaninovel && diag.HasNonAsciiPath && diag.HasNonAsciiExe && diag.CodeBaseErrorCount == 1 && diag.TmpHookFailureCount == 1 && diag.HideManagerReady && diag.TmpFallbackFontReady;

            // ASCII proxy test (junction + hardlink) + safe cleanup (in restricted sandboxes Win32=5 falls back cleanly)
            var launchPlan = Unity10.PrepareLaunchPlan(nonAsciiRoot, proxyBase);
            bool proxyFallbackSafe = !launchPlan.UsedAsciiProxy && (launchPlan.Warning ?? "").Contains("Win32=5") && File.Exists(launchPlan.ExePath);
            bool proxyOk = (launchPlan.UsedAsciiProxy && !Unity10.HasProblematicChars(launchPlan.ExePath) && File.Exists(launchPlan.ExePath) && Directory.Exists(Path.Combine(launchPlan.WorkingDirectory, "Game_Data"))) || proxyFallbackSafe;
            Unity10.CleanupAsciiProxy(nonAsciiRoot, proxyBase);
            bool origIntactAfterCleanup = File.Exists(Path.Combine(nonAsciiRoot, "テストゲーム.exe")) && Directory.Exists(Path.Combine(nonAsciiRoot, "テストゲーム_Data", "Managed"));

            // Coexist mode test: remove Hanhua10 stamp to simulate pre-existing external BepInEx
            File.Delete(Path.Combine(nonAsciiRoot, "BepInEx", "Hanhua10.txt"));
            var probeMap=new Dictionary<string,string>();
            var probeRows=new List<TextEntry>{new TextEntry{Original="こんにちは、世界！",File="scene",Speaker="アリス",Context="テスト"}};
            bool sawRole=false;
            Translator10.RunResumableTranslation(nonAsciiRoot,true,probeRows,probeMap,new Dictionary<string,string>(),cfgTest,()=>false,null,(ls,sc)=>{sawRole=sc.Contains("アリス")&&sc.Contains("テスト");return "你好，世界！";},true);
            if(!sawRole||probeMap.Count!=1||File.Exists(Nani.Target(nonAsciiRoot)))throw new Exception("补翻或角色上下文异常");
            string duplicateDir=Path.Combine(nonAsciiRoot,"BepInEx","plugins","TestDupe");
            Directory.CreateDirectory(duplicateDir);
            string dupe=Path.Combine(duplicateDir,"XUnity.AutoTranslator.Plugin.Core.dll");
            File.WriteAllText(dupe,"test");
            bool blocked=false;
            try{Unity10.CheckPlugins(nonAsciiRoot);}catch(IOException){blocked=true;}
            File.Delete(dupe);
            if(!blocked)throw new Exception("重复插件未拦截");
            string configTest=Path.Combine(nonAsciiRoot,"BepInEx","config","BepInEx.cfg");
            string storyTest=Path.Combine(nonAsciiRoot,"BepInEx","Translation","zh-CN","Text","Hanhua10-Story.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(storyTest));
            File.WriteAllText(storyTest,"original");
            string checkIni=Path.Combine(nonAsciiRoot,"BepInEx","config","AutoTranslatorConfig.ini");
            File.AppendAllText(checkIni,"\r\n[RollbackProbe]\r\nKey=123");
            string savedIni=File.ReadAllText(checkIni);
            string blockedPath=Path.Combine(nonAsciiRoot,".hanhua102","BepInEx.cfg");
            Directory.CreateDirectory(Path.GetDirectoryName(blockedPath));
            File.WriteAllText(blockedPath,"blocked");
            bool recovered=false;
            try{Unity10.Change(nonAsciiRoot,false,dictRun2);}catch(IOException ex){recovered=ex.Message.Contains("已回滚");}
            File.Delete(blockedPath);
            if(!recovered||File.ReadAllText(checkIni)!=savedIni)throw new Exception("回滚失败");
            string coexistMsg = Unity10.Change(nonAsciiRoot, false, dictRun2);
            File.WriteAllText(storyTest+".test","written");
            Unity10.Commit(nonAsciiRoot,storyTest+".test",storyTest);
            File.AppendAllText(configTest,"user-change");
            string coexistRemoveMsg = Unity10.Change(nonAsciiRoot, true, null);
            if(File.ReadAllText(storyTest)!="original"||!File.ReadAllText(configTest).Contains("user-change")) throw new Exception("恢复失败");
            if(MainForm.Issue("a{0}","中{0}{0}")==""||MainForm.Issue("a{0}","中")==""||MainForm.Issue("a{0}","中{0}")!=""||MainForm.Issue("あ","好あ")=="")throw new Exception("查漏测试失败");
            var testRepeated=PlaceholderProtector.Protect("アリス、アリス");
            GlossaryStore.ApplyGlossaryMasks(testRepeated.Masked,glossary,testRepeated);
            bool tokensOk;
            if(PlaceholderProtector.Restore(testRepeated.Masked,testRepeated,out tokensOk)!="爱丽丝、爱丽丝"||!tokensOk)throw new Exception("重复术语失败");
            PlaceholderProtector.Restore("⟦P0⟧⟦P0⟧⟦P1⟧",testRepeated,out tokensOk);
            if(tokensOk)throw new Exception("重复标记未拦截");
            bool coexistOk = coexistMsg.Contains("共存") && coexistRemoveMsg.Contains("退出共存") && Directory.Exists(Path.Combine(nonAsciiRoot, "BepInEx"));

            // Test 9: PlainText scanner must split key=value and never treat translated XUnity lines as untranslated
            string kvRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_1_kv");
            if (Directory.Exists(kvRoot)) Directory.Delete(kvRoot, true);
            Directory.CreateDirectory(Path.Combine(kvRoot, "BepInEx", "Translation", "zh-CN", "Text"));
            File.WriteAllText(Path.Combine(kvRoot, "BepInEx", "Translation", "zh-CN", "Text", "_AutoGeneratedTranslations.txt"), "おはよう=早上好", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(kvRoot, "script.txt"), "こんにちは=你好\r\nさようなら", new UTF8Encoding(false));
            var kvList = ProjectScanner.Scan(kvRoot, new Dictionary<string, string>());
            bool kvOk = !kvList.Any(e => e.Original.Contains("=")) && !kvList.Any(e => e.File.IndexOf("BepInEx", StringComparison.OrdinalIgnoreCase) >= 0) && kvList.Any(e => e.Original == "こんにちは" && e.Status == "已译" && e.Translation == "你好") && kvList.Any(e => e.Original == "さようなら" && e.Status == "未译");

            // Luna JSON bridge test
            MainForm.ExportLunaRengongJson(resRoot, dictRun2);
            bool lunaJsonOk = File.Exists(Path.Combine(resRoot, "Hanhua10-Luna.json")) && File.ReadAllText(Path.Combine(resRoot, "Hanhua10-Luna.json"), Encoding.UTF8).Contains("测试对白第12句");

            // Test 10: One-click AI Proofread with 400 moderation bisection (rescues clean lines, isolates blocked line)
            var prEntries = new List<TextEntry>
            {
                new TextEntry { File = "EquipmentShop", Original = "……いや、やめておくか", Translation = "...不，我应该阻止它。", Context = "上:武器を買うか？", ReviewNote = "短句易歧义" },
                new TextEntry { File = "StoryMain", Original = "でも、まさか…", Translation = "但是，没办法……", Context = "上:裏切り者がいる？", ReviewNote = "短句易歧义" },
                new TextEntry { File = "BlockedScene", Original = "敏感テスト♥セリフ", Translation = "原敏感译文保留", Context = "", ReviewNote = "短句易歧义" },
                new TextEntry { File = "StoryMain", Original = "もう少し重点的に調べるか", Translation = "我们是否应该更深入地调查", Context = "", ReviewNote = "短句易歧义" }
            };
            var prDict = new Dictionary<string, string>
            {
                { "……いや、やめておくか", "...不，我应该阻止它。" },
                { "でも、まさか…", "但是，没办法……" },
                { "敏感テスト♥セリフ", "原敏感译文保留" },
                { "もう少し重点的に調べるか", "我们是否应该更深入地调查" }
            };
            var prRev = new Dictionary<string, string>
            {
                { "……いや、やめておくか", "短句易歧义" },
                { "でも、まさか…", "短句易歧义" },
                { "敏感テスト♥セリフ", "短句易歧义" },
                { "もう少し重点的に調べるか", "短句易歧义" }
            };
            var prRun = Translator10.RunAiProofread(resRoot, true, prEntries, prDict, prRev, cfgTest, () => false, null, (lines, sc) =>
            {
                if (lines.Any(l => l.Contains("♥"))) throw new WebException("Simulated HTTP 400 moderation block");
                var sb = new StringBuilder();
                for (int i = 0; i < lines.Count; i++)
                {
                    string l = lines[i];
                    string fix = l.Contains("やめておくか") ? "……算了，还是不买了" : (l.Contains("まさか") ? "可是，难道说……" : "还是再重点调查一下吧");
                    sb.AppendLine("⟦H" + i.ToString("D3") + "⟧ " + fix);
                }
                return sb.ToString();
            }, (localLines, sc) => "⟦H000⟧ 本地无审查精校成功");
            bool proofreadOk = prRun.SessionOk == 4 && prRun.SessionFail == 0
                && prDict["……いや、やめておくか"] == "……算了，还是不买了"
                && prDict["でも、まさか…"] == "可是，难道说……"
                && prDict["もう少し重点的に調べるか"] == "还是再重点调查一下吧"
                && prDict["敏感テスト♥セリフ"] == "本地无审查精校成功"
                && prRev.Count == 0;

            // Verify journal replay clears resolved proofread markers and auto-cleans polluted "原文:.. || 旧机翻:.." lines
            var replayDict = new Dictionary<string, string>(StringComparer.Ordinal);
            var replayRev = new Dictionary<string, string>(StringComparer.Ordinal);
            ResumeJournal.AppendBatch(resRoot, true, new[] { Tuple.Create("……いや、やめておくか", "...不，我应该阻止它。", "短句易歧义") }, "google");
            ResumeJournal.AppendBatch(resRoot, true, new[] { Tuple.Create("……いや、やめておくか", "原文:……算了，还是不买了 || 旧机翻:...不，我应该阻止它。", "") }, "ai-proofread");
            ResumeJournal.ReplayInto(resRoot, true, replayDict, replayRev);
            bool proofreadPersistOk = replayDict["……いや、やめておくか"] == "……算了，还是不买了" && !replayRev.ContainsKey("……いや、やめておくか");

            // Test 11: Raw document (.srt + .txt) detection, scanning, and format-preserving export
            string docRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_2_doc");
            if (Directory.Exists(docRoot)) Directory.Delete(docRoot, true);
            Directory.CreateDirectory(docRoot);
            string srtFile = Path.Combine(docRoot, "ep01.srt");
            File.WriteAllText(srtFile, "1\r\n00:00:01,000 --> 00:00:03,500\r\nおはよう、今日もいい天気だね。\r\n\r\n2\r\n00:00:04,000 --> 00:00:06,200\r\nさあ、出発しよう！\r\n", new UTF8Encoding(false));
            bool rawDetectOk = DocTranslator.IsRawDocumentFile(srtFile);
            var srtEntries = DocTranslator.ScanDocument(srtFile, new Dictionary<string, string>());
            var srtDict = new Dictionary<string, string> { { "おはよう、今日もいい天気だね。", "早上好，今天天气真不错呢。" }, { "さあ、出発しよう！", "走吧，出发！" } };
            int srtRep;
            string srtOut = DocTranslator.WriteTranslatedDocument(srtFile, srtDict, out srtRep);
            string srtOutTxt = File.ReadAllText(srtOut, Encoding.UTF8);
            bool docOk = rawDetectOk && srtEntries.Count == 2 && srtRep == 2 && srtOutTxt.Contains("00:00:01,000 --> 00:00:03,500") && srtOutTxt.Contains("早上好，今天天气真不错呢。") && File.ReadAllText(srtFile, Encoding.UTF8).Contains("おはよう");

            // Test 12: Recent project history persistence & directory auto-discovery
            RecentHistoryStore.Record(srtFile, "ep01.srt", "文本/字幕", 10, 4, 1, docRoot);
            int discoveredCnt = RecentHistoryStore.ScanFolderForTranslatedProjects(Path.GetDirectoryName(resRoot), docRoot);
            var recLoaded = RecentHistoryStore.Load(docRoot);
            bool recentOk = recLoaded.Count >= 2 && discoveredCnt >= 1 && recLoaded.Any(x => x.Name == "ep01.srt" && x.Remaining == 6 && x.Percent == 40);

            // Test 13: Off-by-one batch shift sentinel (catches monster/skill misalignment & bisects to recover)
            var shiftItems = new List<TranslationBatchItem>
            {
                new TranslationBatchItem { Original = "コウモリ", Scene = "sharedassets2" },
                new TranslationBatchItem { Original = "吸血", Scene = "sharedassets2" },
                new TranslationBatchItem { Original = "ファイアブレス", Scene = "sharedassets2" }
            };
            var shiftRes = Translator10.TranslateBatchWithBisect(shiftItems, null, (lines, sc) =>
            {
                if (lines.Count >= 3)
                    return "⟦H000⟧ 吸血\n⟦H001⟧ 音波\n⟦H002⟧ ……那么，可以请您在这里换衣吗？";
                var sb = new StringBuilder();
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Contains("コウモリ")) sb.AppendLine("⟦H" + i.ToString("D3") + "⟧ 蝙蝠");
                    else if (lines[i].Contains("吸血")) sb.AppendLine("⟦H" + i.ToString("D3") + "⟧ 吸血");
                    else sb.AppendLine("⟦H" + i.ToString("D3") + "⟧ 火焰吐息");
                }
                return sb.ToString();
            }, null);
            bool shiftGuardOk = shiftRes.ContainsKey("コウモリ") && shiftRes["コウモリ"].Item1 == "蝙蝠"
                && shiftRes.ContainsKey("ファイアブレス") && shiftRes["ファイアブレス"].Item1 == "火焰吐息";

            // Test 14: Glossary batch unify replacement on existing translations
            var gDict = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "コウモリ", "吸血" },
                { "フィアナとセリュネ", "菲安娜和Selyne一起出发" }
            };
            var gTerms = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "コウモリ", "蝙蝠" },
                { "菲安娜", "菲亚娜" },
                { "Selyne", "塞琳" }
            };
            List<Tuple<string, string, string>> gChanged;
            int gCnt = GlossaryStore.ApplyToTranslations(gDict, gTerms, out gChanged);
            bool glossaryApplyOk = gCnt == 2 && gDict["コウモリ"] == "蝙蝠" && gDict["フィアナとセリュネ"] == "菲亚娜和塞琳一起出发";

            // Test 15: Live single-line OCR AI translation path (offline mock)
            string ocrCh;
            string ocrTr = Translator10.TranslateSingleLineLive("おい、そっちに行くな！", new TranslatorConfig(), null, out ocrCh, (lines, sc) => "喂，别往那边走！");
            bool ocrAiOk = ocrTr == "喂，别往那边走！";

            // Test 16 (P0-01): Proxy cleanup ownership guard (never delete unowned dirs or unknown user files)
            string guardDir = Path.Combine(Path.GetTempPath(), "Hanhua10_GuardTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(guardDir);
            string userFile = Path.Combine(guardDir, "important_save.dat");
            File.WriteAllText(userFile, "KEEP_ME", Encoding.UTF8);
            Unity10.CleanupProxyDir(guardDir, nonAsciiRoot); // no .hanhua_proxy.txt -> must keep file!
            bool unownedKept = File.Exists(userFile);
            File.WriteAllLines(Path.Combine(guardDir, ".hanhua_proxy.txt"), new[] { "root=" + Path.GetFullPath(nonAsciiRoot), "file=Game.exe" }, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(guardDir, "Game.exe"), "DUMMY", Encoding.UTF8);
            Unity10.CleanupProxyDir(guardDir, nonAsciiRoot); // must delete Game.exe but preserve important_save.dat!
            bool unknownUserKept = File.Exists(userFile) && !File.Exists(Path.Combine(guardDir, "Game.exe"));
            try { Directory.Delete(guardDir, true); } catch { }
            bool proxyOwnerOk = unownedKept && unknownUserKept;

            // Test 17 (P0-02): HardLink filename collision must abort proxy without overwriting Game.exe
            string collRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_25_【冲突】Game");
            if (Directory.Exists(collRoot)) Directory.Delete(collRoot, true);
            Directory.CreateDirectory(Path.Combine(collRoot, "テスト_Data", "Managed"));
            File.WriteAllBytes(Path.Combine(collRoot, "UnityPlayer.dll"), new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(Path.Combine(collRoot, "テスト.exe"), BuildMinimalPeX64());
            File.WriteAllText(Path.Combine(collRoot, "Game.exe"), "ORIGINAL_GAME_EXE_CONTENT", Encoding.UTF8);
            var collPlan = Unity10.PrepareLaunchPlan(collRoot, Path.Combine(Path.GetTempPath(), "Hanhua10_CollProxy_" + Guid.NewGuid().ToString("N")));
            bool hardlinkCollisionOk = !collPlan.UsedAsciiProxy && File.ReadAllText(Path.Combine(collRoot, "Game.exe"), Encoding.UTF8) == "ORIGINAL_GAME_EXE_CONTENT";

            // Test 18 (P0-03 & P1): Atomic merge Nani.Save + regex pattern deduplication + non-cascading glossary
            var rxMap1 = new Dictionary<string, string>(StringComparer.Ordinal) { { "スロット {0} / 空", "存档位 {0} / 空" }, { "古いセリフ", "旧台词" } };
            Nani.Save(resRoot, rxMap1);
            var rxMap2 = new Dictionary<string, string>(StringComparer.Ordinal) { { "スロット {0} / 空", "槽位 {0} / 空" } };
            Nani.Save(resRoot, rxMap2);
            string[] savedLines = File.ReadAllLines(Nani.Target(resRoot), Encoding.UTF8);
            int rxCount = savedLines.Count(l => l.StartsWith("r:\"^スロット", StringComparison.Ordinal));
            bool atomicSaveOk = rxCount == 1 && savedLines.Any(l => l.Contains("古いセリフ=旧台词")) && savedLines.Any(l => l.Contains("槽位 $1 / 空"));

            var casDict = new Dictionary<string, string>(StringComparer.Ordinal) { { "k1", "菲安娜和菲亚娜" } };
            var casTerms = new Dictionary<string, string>(StringComparer.Ordinal) { { "菲安娜", "菲亚娜" }, { "菲亚娜", "菲雅娜" } };
            List<Tuple<string, string, string>> casChanged;
            GlossaryStore.ApplyToTranslations(casDict, casTerms, out casChanged);
            bool glossaryNoCascadeOk = casDict["k1"] == "菲亚娜和菲雅娜";

            // Test 19 (P1): Multi-threaded (4 workers) concurrent translation + live dict snapshot
            var mtEntries = new List<TextEntry>();
            for (int i = 0; i < 40; i++)
                mtEntries.Add(new TextEntry { File = "mt_scene_" + (i / 10), Path = i.ToString(), Original = "並列テスト文" + i + "です。", Status = "待译" });
            var mtDict = new Dictionary<string, string>(StringComparer.Ordinal);
            var mtRev = new Dictionary<string, string>(StringComparer.Ordinal);
            bool mtSnapOk = true;
            var mtCfg = new TranslatorConfig { Mode = "google", BatchMaxItems = 5, MaxConcurrency = 4, RequestDelayMs = 0, AutoUseGlossary = false };
            string mtRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_25_mt");
            if (Directory.Exists(mtRoot)) Directory.Delete(mtRoot, true);
            Directory.CreateDirectory(mtRoot);
            var mtRun = Translator10.RunResumableTranslation(mtRoot, false, mtEntries, mtDict, mtRev, mtCfg, () => false, p =>
            {
                try { lock (mtDict) { var copy = new Dictionary<string, string>(mtDict, StringComparer.Ordinal); if (copy.Count < 0) mtSnapOk = false; } }
                catch { mtSnapOk = false; }
            }, (lines, sc) => string.Join("\n", lines.Select(l => l.Replace("並列テスト文", "并发测试句").Replace("です。", "。")).ToArray()), false, 4);
            bool multiThreadOk = mtSnapOk && mtRun.SessionOk == 40 && mtDict.Count == 40;

            // Test 20 (P0-01 partial manifest + unowned dir): empty manifest must NOT delete any file, and PrepareLaunchPlan must reject unowned dir
            string partialDir = Path.Combine(Path.GetTempPath(), "Hanhua10_PartialTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(partialDir);
            string pUserFile = Path.Combine(partialDir, "user_note.txt");
            File.WriteAllText(pUserFile, "SAFE", Encoding.UTF8);
            File.WriteAllLines(Path.Combine(partialDir, ".hanhua_proxy.txt"), new[] { "root=" + Path.GetFullPath(nonAsciiRoot) }, new UTF8Encoding(false));
            Unity10.CleanupProxyDir(partialDir, nonAsciiRoot); // no file= manifest -> must keep user_note.txt!
            bool proxyPartialOk = File.Exists(pUserFile);
            try { Directory.Delete(partialDir, true); } catch { }

            // Test 21 (.ks Shift-JIS encoding preservation + [r] tag protection + scanned-line-only write-back)
            string ksRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_27_ks");
            if (Directory.Exists(ksRoot)) Directory.Delete(ksRoot, true);
            Directory.CreateDirectory(ksRoot);
            string ksPath = Path.Combine(ksRoot, "test.ks");
            var sjis = Encoding.GetEncoding(932);
            File.WriteAllText(ksPath, "*start\n　おはよう[r]世界。\n　タグ壊れ[p]\n", sjis);
            var ksEntries = new List<TextEntry>
            {
                new TextEntry { File = "test.ks", Path = "line/1", Original = "おはよう[r]世界。", Kind = "kag-ks" },
                new TextEntry { File = "test.ks", Path = "line/2", Original = "タグ壊れ[p]", Kind = "kag-ks" }
            };
            var ksMap = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "おはよう[r]世界。", "这是早上好[r]世界，我们出发。" },
                { "タグ壊れ[p]", "标签被删掉了" } // missing [p] -> must be rejected by PlaceholderProtector.Valid!
            };
            int ksChanged = MainForm.WriteBackKagFileSafe(ksPath, ksEntries, ksMap);
            string ksEolCheck;
            Encoding ksAfterEnc = MainForm.DetectScriptEncoding(ksPath, out ksEolCheck);
            string ksAfter = File.ReadAllText(ksPath, ksAfterEnc);
            bool kagShiftJisOk = ksChanged == 1 && ksAfter.Contains("这是早上好[r]世界，我们出发。") && !ksAfter.Contains("?") && ksAfter.Contains("タグ壊れ[p]") && !ksAfter.Contains("\r\n");

            // Test 22 (Renamed Unity launcher EXE paired with *_Data)
            string renUnity = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_27_renunity");
            if (Directory.Exists(renUnity)) Directory.Delete(renUnity, true);
            Directory.CreateDirectory(Path.Combine(renUnity, "HailDicktator_Data", "Managed"));
            File.WriteAllBytes(Path.Combine(renUnity, "UnityPlayer.dll"), new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(Path.Combine(renUnity, "点我开始游戏.exe"), BuildMinimalPeX64());
            string renReason;
            bool renamedUnityOk = Unity10.Is(renUnity) && Unity10.IsMonoX64(renUnity, out renReason)
                && Path.GetFileName(Unity10.Exe(renUnity)) == "点我开始游戏.exe"
                && Path.GetFileName(Unity10.DataDir(renUnity)) == "HailDicktator_Data";

            // Test 23 (RPG Maker custom JS plugin lexer & safe write-back: skips comments/keys/loaders, protects ${expr})
            string jsTestRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_28_rpgjs");
            if (Directory.Exists(jsTestRoot)) Directory.Delete(jsTestRoot, true);
            Directory.CreateDirectory(Path.Combine(jsTestRoot, "js", "plugins"));
            string sampleJs = Path.Combine(jsTestRoot, "js", "plugins", "ClickerUpgrade.js");
            File.WriteAllText(sampleJs,
                "/*:\n * @plugindesc 強化ストアの説明コメント\n */\n"
                + "(() => {\n"
                + "  // 指先の技コメント\n"
                + "  const obj = { \"名前キー\": \"指先の技\", msg: `残り${gold}円です` };\n"
                + "  ImageManager.loadPicture(\"画像ファイル\");\n"
                + "})();\n", new UTF8Encoding(false));
            var jsTokens = RpgJsPluginUtil.ExtractSafeDisplayTokens(File.ReadAllText(sampleJs, Encoding.UTF8));
            bool jsLexOk = jsTokens.Count == 2 && jsTokens.Any(t => t.Decoded == "指先の技") && jsTokens.Any(t => t.Decoded == "残り${gold}円です");
            var jsMap = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "指先の技", "指尖技巧" },
                { "残り${gold}円です", "剩余${gold}日元" }
            };
            int jsReplaced = RpgJsPluginUtil.WriteBackOneJs(sampleJs, jsMap);
            string jsAfter = File.ReadAllText(sampleJs, Encoding.UTF8);
            bool rpgJsPluginOk = jsLexOk && jsReplaced == 2
                && jsAfter.Contains("@plugindesc 強化ストアの説明コメント")
                && jsAfter.Contains("\"名前キー\": \"指尖技巧\"")
                && jsAfter.Contains("`剩余${gold}日元`")
                && jsAfter.Contains("loadPicture(\"画像ファイル\")");

            // Test 24 (Cloud-400 bisect rescue + decoupled async local queue: clean lines stay on cloud, only poisoned sub-batch goes to local!)
            var decEntries = new List<TextEntry>();
            for (int i = 0; i < 12; i++)
                decEntries.Add(new TextEntry { File = "dec_scene", Path = i.ToString(), Original = i == 10 ? "敏感テストセリフです。" : ("正常テスト文" + i + "です。"), Status = "待译" });
            var decDict = new Dictionary<string, string>(StringComparer.Ordinal);
            var decRev = new Dictionary<string, string>(StringComparer.Ordinal);
            int cloudTranslated = 0, localTranslated = 0;
            var decCfg = new TranslatorConfig { Mode = "openai", BatchMaxItems = 12, MaxConcurrency = 4, RequestDelayMs = 0, LocalBatchMaxItems = 6, LocalRequestDelayMs = 0, AutoUseGlossary = false };
            string decRoot = Path.Combine(Environment.CurrentDirectory, "outputs", "selftest_10_29_decoupled");
            if (Directory.Exists(decRoot)) Directory.Delete(decRoot, true);
            Directory.CreateDirectory(decRoot);
            var decRun = Translator10.RunResumableTranslation(decRoot, false, decEntries, decDict, decRev, decCfg, () => false, null,
                (lines, sc) =>
                {
                    if (lines.Any(l => l.Contains("敏感テストセリフ"))) throw new Exception("HTTP 400 BadRequest: data_inspection_failed");
                    System.Threading.Interlocked.Add(ref cloudTranslated, lines.Count);
                    return string.Join("\n", lines.Select(l => l.Replace("正常テスト文", "云端正常句").Replace("です。", "。")).ToArray());
                }, false, 2,
                (lines, sc) =>
                {
                    System.Threading.Interlocked.Add(ref localTranslated, lines.Count);
                    return string.Join("\n", lines.Select(l => l.Replace("敏感テストセリフ", "本地敏感句").Replace("正常テスト文", "本地顺带句").Replace("です。", "。")).ToArray());
                });
            bool decoupledFallbackOk = decRun.SessionOk == 12 && decRun.SessionFail == 0 && decDict.Count == 12 && cloudTranslated >= 6 && localTranslated <= 6 && decDict["敏感テストセリフです。"] == "本地敏感句。";

            File.AppendAllText(report,
                Environment.NewLine + "naniDupOk=" + naniDupOk +
                Environment.NewLine + "naniMarkupOk=" + naniMarkupOk +
                Environment.NewLine + "naniCtxOk=" + naniCtxOk +
                Environment.NewLine + "bisectOk=" + bisectOk +
                Environment.NewLine + "resumeSkipOk=" + resumeSkipOk + " (recovered=" + recoveredBeforeRun2 + ", run2Sent=" + run2SentLines + ")" +
                Environment.NewLine + "unityCfgOk=" + unityCfgOk +
                Environment.NewLine + "diagOk=" + diagOk +
                Environment.NewLine + "proxyUsed="+launchPlan.UsedAsciiProxy+Environment.NewLine+"proxyOk=" + proxyOk + " (origIntact=" + origIntactAfterCleanup + ", warn=" + (launchPlan.Warning ?? "") + ")" +
                Environment.NewLine + "repairAndSpeaker=True"+Environment.NewLine+"ordinaryJsonAndLegacyAndInterruptedRecovery=True"+Environment.NewLine+"rpgRestoreAndEditGuard=True"+Environment.NewLine+"rollbackAndControlChecks=True"+Environment.NewLine+"coexistOk=" + coexistOk +
                Environment.NewLine + "kvOk=" + kvOk +
                Environment.NewLine + "lunaJsonOk=" + lunaJsonOk +
                Environment.NewLine + "proofreadOk=" + proofreadOk +
                Environment.NewLine + "proofreadPersistOk=" + proofreadPersistOk +
                Environment.NewLine + "docOk=" + docOk +
                Environment.NewLine + "recentOk=" + recentOk +
                Environment.NewLine + "shiftGuardOk=" + shiftGuardOk +
                Environment.NewLine + "glossaryApplyOk=" + glossaryApplyOk +
                Environment.NewLine + "ocrAiOk=" + ocrAiOk +
                Environment.NewLine + "proxyOwnerOk=" + proxyOwnerOk +
                Environment.NewLine + "hardlinkCollisionOk=" + hardlinkCollisionOk +
                Environment.NewLine + "atomicSaveOk=" + atomicSaveOk +
                Environment.NewLine + "glossaryNoCascadeOk=" + glossaryNoCascadeOk +
                Environment.NewLine + "multiThreadOk=" + multiThreadOk +
                Environment.NewLine + "proxyPartialOk=" + proxyPartialOk +
                Environment.NewLine + "kagShiftJisOk=" + kagShiftJisOk +
                Environment.NewLine + "renamedUnityOk=" + renamedUnityOk +
                Environment.NewLine + "rpgJsPluginOk=" + rpgJsPluginOk +
                Environment.NewLine + "decoupledFallbackOk=" + decoupledFallbackOk,
                Encoding.UTF8);

            bool allPass = list.Count >= 2 && noDictSource && changed >= 2 && after.Contains("尤特") && after.Contains("我听说这里通往异界")
                && arcNote.Contains("文件重定向补丁") && renHasOld && renSkippedCache
                && naniDupOk && naniMarkupOk && naniCtxOk && bisectOk && resumeSkipOk
                && unityCfgOk && diagOk && proxyOk && origIntactAfterCleanup && coexistOk && kvOk && lunaJsonOk && proofreadOk && proofreadPersistOk && docOk && recentOk
                && shiftGuardOk && glossaryApplyOk && ocrAiOk
                && proxyOwnerOk && hardlinkCollisionOk && atomicSaveOk && glossaryNoCascadeOk && multiThreadOk
                && proxyPartialOk && kagShiftJisOk && renamedUnityOk && rpgJsPluginOk && decoupledFallbackOk;
            return allPass ? 0 : 2;
        }
        catch(Exception ex)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(report));
            File.WriteAllText(report,"ERROR="+ex.ToString(),Encoding.UTF8);
            return 1;
        }
    }

    static void WriteAlignedStr(BinaryWriter w, string s)
    {
        byte[] b = Encoding.UTF8.GetBytes(s);
        w.Write(b.Length);
        w.Write(b);
        int pad = (4 - (b.Length & 3)) & 3;
        while (pad-- > 0) w.Write((byte)0);
    }

    static byte[] BuildSyntheticNaniAsset()
    {
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(0); w.Write(0);
            WriteAlignedStr(w, "story_010");
            WriteAlignedStr(w, "a1b2c3d4");
            string[] keys = { "~1", "~2", "~3", "~4" };
            string[] vals = { "いまだ！", "そっちに行ったよ！", "<color=#ff0000>{hero}</color>、危ない！", "いまだ！" };
            w.Write(keys.Length);
            foreach (string k in keys) WriteAlignedStr(w, k);
            w.Write(vals.Length);
            foreach (string v in vals) WriteAlignedStr(w, v);
            w.Write(0); w.Write(0);
            return ms.ToArray();
        }
    }

    static byte[] BuildMinimalPeX64()
    {
        byte[] pe = new byte[256];
        pe[0] = (byte)'M'; pe[1] = (byte)'Z';
        pe[60] = 0x80; // PE header offset = 128
        pe[128] = (byte)'P'; pe[129] = (byte)'E'; pe[130] = 0; pe[131] = 0;
        pe[132] = 0x64; pe[133] = 0x86; // 0x8664 = AMD64
        return pe;
    }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    static void EnableHighDpi()
    {
        try
        {
            if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
        }
        catch { }
        try
        {
            if (SetProcessDpiAwareness(2) == 0) return; // PROCESS_PER_MONITOR_DPI_AWARE
        }
        catch { }
        try { SetProcessDPIAware(); } catch { }
    }

    [STAThread] static void Main(string[] args){
        EnableHighDpi();
        if(args!=null&&args.Length==4&&args[0]=="--test-story-google"){
        try{
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            var lines=Nani.Scan(args[1]).Where(x=>x.File==args[2]&&Nani.Safe(x.Original)).OrderBy(x=>int.Parse(x.Path)).Take(12).Select(x=>x.Original).ToArray();
            if(!lines.Any()||Directory.Exists(args[3]))Environment.Exit(2);
            var map=new Dictionary<string,string>();
            MainForm.TranslateStory(lines,map);
            Nani.Save(args[3],map);
            Environment.Exit(map.Count==0?3:0);
        }catch(Exception ex){File.WriteAllText(Path.Combine(Path.GetTempPath(),"HanhuaStoryTestError.txt"),ex.Message);Environment.Exit(1);}
    }if(args!=null && args.Length>=2 && args[0]=="--retranslate"){ ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12; ServicePointManager.DefaultConnectionLimit=16; Environment.Exit(AiRetranslateCli.Run(args)); return; }if(args!=null && args.Contains("--self-test")){ Environment.Exit(SelfTest.Run(args)); return; } Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); bool first;
        using(var guard=new System.Threading.Mutex(true,@"Local\HanhuaStudioDesktop",out first)){
            if(!first){MessageBox.Show("一键汉化已在运行，请使用已打开的窗口。");return;}
            Application.Run(new MainForm());
        } }
}


























