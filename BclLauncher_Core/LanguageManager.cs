using System.IO;
using System.Text.Json;
using System.Windows;

namespace BclLauncher_Core
{
    public static class LanguageManager
    {
        private static string _current = "zh-CN";
        private static ResourceDictionary? _currentDict;

        public static string Current => _current;

        public static event Action? Changed;

        public static void Apply(string lang)
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;

                if (string.IsNullOrEmpty(lang)) lang = "zh-CN";
                if (lang != "en-US") lang = "zh-CN";

                if (_currentDict != null)
                {
                    app.Resources.MergedDictionaries.Remove(_currentDict);
                    _currentDict = null;
                }

                var dict = Build(lang);
                app.Resources.MergedDictionaries.Add(dict);

                _currentDict = dict;
                _current = lang;

                BclLogger.Log($"语言：已切换到 {lang}");
                Changed?.Invoke();
            }
            catch (Exception ex)
            {
                BclLogger.Warn($"语言切换失败 {ex.Message}");
            }
        }

        public static void InitFromConfig()
        {
            string lang = "zh-CN";
            try
            {
                string path = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "BasicCraftLauncher", "bcl_language.json");

                if (File.Exists(path))
                {
                    var doc = JsonDocument.Parse(File.ReadAllText(path));
                    if (doc.RootElement.TryGetProperty("Language", out var l))
                        lang = l.GetString() ?? "zh-CN";
                }
            }
            catch { }

            Apply(lang);
        }

        private static ResourceDictionary Build(string lang)
        {
            var d = new ResourceDictionary();

            if (lang == "en-US")
            {
                d["TabHome"] = "Home";
                d["TabDownload"] = "Download";
                d["TabOnline"] = "Online";
                d["TabSettings"] = "Settings";
                d["TabMore"] = "More";
                d["UserNotLoggedIn"] = "Not logged in";

                d["NavGame"] = "Game";
                d["NavOnline"] = "Online";
                d["NavPersonalize"] = "Personalize";
                d["NavOther"] = "Other";

                d["SetGameLaunchOptions"] = "Launch Options";
                d["SetVersionIsolation"] = "Default version isolation";
                d["SetVerIsoOff"] = "Off";
                d["SetVerIsoMod"] = "Isolate moddable versions";
                d["SetVerIsoNonRelease"] = "Isolate non-release versions";
                d["SetVerIsoModNonRelease"] = "Isolate moddable and non-release versions";
                d["SetVerIsoAll"] = "Isolate all versions";

                d["SetWindowTitle"] = "Game window title";
                d["SetDefaultPlaceholder"] = "Default";
                d["SetCustomInfo"] = "Custom info";
                d["SetLauncherVisibility"] = "Launcher visibility";
                d["SetVisClose"] = "Close immediately after game starts";
                d["SetVisHideClose"] = "Hide after game starts, close after game exits";
                d["SetVisHideReopen"] = "Hide after game starts, reopen after game exits";
                d["SetVisMinimize"] = "Minimize after game starts";
                d["SetVisKeep"] = "Keep unchanged after game starts";

                d["SetProcessPriority"] = "Process priority";
                d["SetPrioLow"] = "Low";
                d["SetPrioBelowNormal"] = "Below normal";
                d["SetPrioNormal"] = "Normal (balanced)";
                d["SetPrioAboveNormal"] = "Above normal";
                d["SetPrioHigh"] = "High";
                d["SetPrioRealtime"] = "Realtime";

                d["SetWindowSize"] = "Window size";
                d["SetWinFullscreen"] = "Fullscreen";
                d["SetWinDefault"] = "Default";
                d["WidgetDownloading"] = "Downloading...";
                d["TcErrProcessExited"] = "terracotta process already exited (args: {0}); check whether the exe is the right version";
                d["TcErrProcessExitedNoArg"] = "terracotta exited immediately. Check that the exe is complete and compatible with this launcher.";
                d["SetWinMatchLauncher"] = "Match launcher size";
                d["SetWinCustom"] = "Custom size";
                d["SetWinMaximized"] = "Maximized";

                d["SetJavaSettings"] = "Java Settings";
                d["SetJavaAuto"] = "Automatic (match best Java by game version)";
                d["SetJavaManual"] = "Manual selection";
                d["SetJavaAutoTip"] = "Java will be matched automatically based on the selected game version.";
                d["SetJavaManualTipPrefix"] = "Selected: {0}";
                d["SetJavaManualTipNone"] = "Please select a Java.";
                d["SetJavaRescan"] = "Rescan Java";

                d["SetMemoryAlloc"] = "Memory Allocation";
                d["SetMemoryAuto"] = "Automatic";
                d["SetMemoryCustom"] = "Custom";
                d["SetMemoryOptimize"] = "Optimize memory before launching";
                d["SetMemoryUsedLabel"] = "Used memory";
                d["SetMemoryGameAlloc"] = "Game allocation";

                d["SetMpOptions"] = "Multiplayer Options";
                d["SetMpCorePath"] = "Multiplayer core path";
                d["SetBrowse"] = "Browse";
                d["SetMpAutoDetect"] = "Auto detect";
                d["SetMpReuseInstance"] = "Reuse a running Terracotta instance on start";
                d["SetMpCloseOnExit"] = "Close Terracotta process after game exits";
                d["SetMpProbeTimeout"] = "Probe timeout (s)";
                d["SetMpLog"] = "Multiplayer Log";

                d["SetBackground"] = "Background";
                d["SetFloatingTitle"] = "Desktop floating ball";
                d["SetFloatingDesc"] = "Show a draggable launcher icon on the desktop. Hover it to launch the game, pick a version or open version settings.";
                d["SetFloatingOn"] = "Show the floating ball";
                d["SetFloatingOff"] = "Hide the floating ball";
                d["SetFloatingTip"] = "Drag it against a screen edge to tuck it into a strip; hover the strip to bring it back.";
                d["FloatLaunch"] = "Launch game";
                d["FloatSelectVersion"] = "Select version";
                d["FloatVersionSettings"] = "Version settings";
                d["FloatOpenWindow"] = "Open BCL window";
                d["FloatExit"] = "Quit BCL";
                d["SetFontTitle"] = "Font";
                d["SetFontDesc"] = "Change the launcher UI font. Applies to all windows immediately.";
                d["SetFontDefault"] = "System default";
                d["SetFontBcl"] = "Alimama FangYuanTi";
                d["SetFontWeightTitle"] = "Font weight";
                d["SetFontWeightNormal"] = "Normal";
                d["SetFontWeightBold"] = "Bold";
                d["SetBgDefault"] = "Default (white)";
                d["SetBgColor"] = "Custom color";
                d["SetBgImage"] = "Image";
                d["SetImageOptions"] = "Image Options";
                d["SetImagePath"] = "Image path";
                d["SetOpacity"] = "Opacity";
                d["SetBgBlur"] = "Background blur";
                d["SetPanelEffects"] = "Panel Effects";
                d["SetPanelOpacity"] = "Panel opacity";
                d["SetPanelBlur"] = "Panel blur";
                d["SetPanelBlurTip"] = "Panel blur renders a blurred bitmap in real time and may cause slight performance overhead. If you notice stutter while scrolling or switching pages, lower this value.";
                d["SetHomeDisplay"] = "Home Display";
                d["SetHomeDefault"] = "Show default home";
                d["SetHomeWeb"] = "Show web page";
                d["SetHomeWebTip"] = "Enter a URL starting with http:// or https://. The home page will be embedded via WebView2.";
                d["SetBgm"] = "Background Music";
                d["SetBgmFile"] = "Music file";
                d["SetVolume"] = "Volume";
                d["SetBgmAutoPlay"] = "Auto play when launcher starts";
                d["SetBgmFormatTip"] = "Supports .mp3 / .wav / .wma / .m4a and other Windows Media formats. Volume only affects the launcher, not the system volume.";
                d["SetResetDefault"] = "Reset to Default";

                d["SetLanguage"] = "Language";
                d["SetUiLanguage"] = "UI language";
                d["SetLangChinese"] = "Chinese (Simplified)";
                d["SetLangEnglish"] = "English";
                d["SetLangTip"] = "Switch the UI language. Tabs, sidebar and username update immediately.";
                d["SetCommunity"] = "Community Resources";
                d["SetFileNameFormat"] = "File name format";
                d["SetModManageStyle"] = "Mod management style";
                d["SetModStyle1"] = "Title shows translated name, details show file name";
                d["SetModStyle2"] = "Title shows file name, details show translated name";
                d["SetModStyle3"] = "Show translated name only";
                d["SetModStyle4"] = "Show English name only";
                d["SetPreview"] = "Preview";
                d["SetCommunityTip"] = "Note: create is the mod's English name (modid), 机械动力 is its Chinese translated name. The file name format only takes effect when saving a mod from the download page.";

                d["SetChooseTerracottaTitle"] = "Select terracotta.exe";
                d["SetTerracottaFilter"] = "terracotta.exe|terracotta.exe|Executable files|*.exe|All files|*.*";
                d["SetChooseBgImageTitle"] = "Select background image";
                d["SetImageFilter"] = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*";
                d["SetChooseBgmTitle"] = "Select background music file";
                d["SetAudioFilter"] = "Audio files|*.mp3;*.wav;*.wma;*.m4a;*.aac;*.flac|All files|*.*";

                d["HomeReady"] = "Ready";
                d["HomeNotLoggedIn"] = "Not logged in";
                d["HomeLaunchGame"] = "Launch Game";
                d["HomeLaunching"] = "Launching...";
                d["HomeSelectVersion"] = "Select Version";
                d["HomeStatusLoadingAccount"] = "Loading account";
                d["HomeStatusLoginAccount"] = "Signing in";
                d["HomeStatusLaunching"] = "Launching game";
                d["HomeStatusReady"] = "Ready";
                d["HomeStatusFailed"] = "Failed";
                d["HomeStatusGameStarted"] = "Game started";
                d["HomeStatusCheckVersion"] = "Checking version";
                d["HomeStatusWebLoading"] = "Loading page";
                d["HomeStatusWebLoaded"] = "Loaded";
                d["HomeStatusWebFailed"] = "Load failed";
                d["HomeCurrentVersion"] = "Current version";
                d["HomeCurrentVersionNone"] = "Current version: not selected";

                d["DlSideGame"] = "Vanilla Game";
                d["DlSideMod"] = "Mods";
                d["DlSideModpack"] = "Modpacks";
                d["DlSideResourcepack"] = "Resource Packs";
                d["DlSideDatapack"] = "Data Packs";
                d["DlSideShader"] = "Shaders";
                d["DlSideWorld"] = "Worlds";
                d["DlTypeWorld"] = "World";
                d["DlSideFavorites"] = "Favorites";
                d["DlFavoritesCount"] = "Favorites, {0} resources";
                d["DlNoFavorites"] = "No favorites yet\nClick \"Favorite\" on a resource detail page";
                d["DlFavAdd"] = "☆ Favorite";
                d["DlFavRemove"] = "★ Favorited";
                d["DlFavCatNew"] = "＋ New Category";
                d["DlFavCatConfirm"] = "OK";
                d["DlFavCatCancel"] = "Cancel";
                d["DlFavOpen"] = "Open";
                d["DlFavCatTotal"] = "Favorites: {0} categories / {1} resources";
                d["DlFavInCategory"] = "Favorites · {0} · {1} resources";
                d["DlFavCatEmpty"] = "No favorites in this category yet\nTap \"Favorite\" on a resource detail page";
                d["DlFavNameEmpty"] = "Category name cannot be empty";
                d["DlFavNameExists"] = "Category already exists";
                d["DlFavCatCreated"] = "Category \"{0}\" created";
                d["DlFavCatTitle"] = "Save to category";
                d["DlFavSearch"] = "Search categories or favorites";
                d["DlFavSearchNoResult"] = "No matching results";
                d["DlFavDelete"] = "Delete";
                d["DlFavCatRemoved"] = "Category \"{0}\" removed";
                d["DlFavCollect"] = "Favorite";
                d["DlFavCollected"] = "Favorited";
                d["DlFavCatNewLabel"] = "Or enter a new category name";
                d["DlSearchPlaceholder"] = "Search resources...";
                d["DlSearch"] = "Search";
                d["DlSourceAny"] = "All sources";
                d["DlSourceLoading"] = "the other source is still loading";
                d["DlLoadingSearchAny"] = "Loading from Modrinth and CurseForge...";
                d["DlLoadingSearchCf"] = "Loading from CurseForge...";
                d["DlPartialSources"] = "Some sources are unavailable; showing the rest";
                d["DlAllVersions"] = "All versions";
                d["DlAllLoaders"] = "All loaders";
                d["DlAllReleases"] = "All versions";
                d["DlSelectCategory"] = "Select a category on the left";
                d["DlDownload"] = "Download";
                d["DlLoadingVersions"] = "Loading official game versions...";
                d["DlLoadingHot"] = "Loading popular resources...";
                d["DlLoadingSearch"] = "Loading from Modrinth...";
                d["DlSearchEmpty"] = "Please enter a search keyword!";
                d["DlCancelled"] = "Download cancelled";
                d["DlFailed"] = "Download failed";
                d["DlSearchFailed"] = "Search failed";
                d["DlHotFailed"] = "Failed to load popular resources";
                d["DlVersionsFailed"] = "Failed to load version list";
                d["DlNoResults"] = "No results found";
                d["DlNoHotResources"] = "No popular resources in this category";
                d["DlNoGroupVersions"] = "No versions in this group";
                d["DlNetworkError"] = "Network error";
                d["DlTimeout"] =
                    "Network timeout: the server did not respond within 30 seconds.\n\n" +
                    "Modrinth can be slow from your region. Try again, or enable a proxy/accelerator.\n\n" +
                    "Original error: ";
                d["DlConnFailed"] = "Could not reach the server. Check your network and try again.";
                d["DlStatusAllVersions"] = "All versions, {0} total";
                d["DlStatusSeries"] = "{0}, {1} versions";
                d["DlStatusHotCount"] = "Popular ranking, {0} resources";
                d["DlStatusSearchCount"] = "Search complete, {0} results";
                d["DlTypeModpack"] = "Modpack";
                d["DlTypeResourcepack"] = "Resource Pack";
                d["DlTypeShader"] = "Shader";
                d["DlTypeDatapack"] = "Data Pack";
                d["DlNameConflictTitle"] = "Name conflict";
                d["DlNameConflict"] = "Instance name cannot be the same as the vanilla version ({0}).\nBecause the loader needs to keep the vanilla as a base dependency, using the same name will overwrite it.\n\nPlease use a different name, e.g. {0}-{1} or MyWorld.";
                d["DlTipTitle"] = "Tip";
                d["DlErrorTitle"] = "Error";
                d["DlDoneTitle"] = "Done";
                d["DlPartialFailed"] = "Partial resources failed";
                d["DlException"] = "Exception";
                d["DlMore"] = "more";
                d["DlInstanceExists"] = "Instance {0} already exists. Re-download?";
                d["DlGettingVersionInfo"] = "Getting version info for {0}...";
                d["DlVersionInfoDone"] = "Version info downloaded";
                d["DlMissingClient"] = "Missing client download info";
                d["DlMissingAssetIndex"] = "Missing asset index";
                d["DlDownloadingLibs"] = "Downloading libraries ({0}/{1})";
                d["DlDownloadingAssets"] = "Downloading assets ({0}/{1})";
                d["DlLibsClientDone"] = "Libraries and client downloaded";
                d["DlAssetsFailed"] = "{0} assets failed, may affect the game.\n{1}";
                d["DlVanillaExists"] = "Vanilla {0} already exists, skipping download";
                d["DlInstallingOptifine"] = "Downloading OptiFine...";
                d["DlDownloadingOptifine"] = "Downloading OptiFine...";
                d["DlInstallingLoader"] = "Installing {0}...";
                d["DlInstallingLoaderLong"] = "Installing {0}... (first install may take a while)";
                d["DlOptifineNotFound"] = "No OptiFine found for {0}, please download manually.";
                d["DlInstallerDownloadFailed"] = "Cannot download installer, please check network.";
                d["DlNoJavaForLoader"] = "Java not found, cannot auto-install. Please install the loader manually.";
                d["DlInstallTimeout"] = "{0} install timed out (15 min), forcefully stopped.\nPossible cause: slow network or installer needs to download many dependencies.";
                d["DlInstallTimeoutTitle"] = "Install timeout";
                d["DlInstallErrorCode"] = "Installer returned error code {0}\n{1}";
                d["DlInstallFailedTitle"] = "Install failed";
                d["DlInstallLogPath"] = "Installer full log: {0}";
                d["DlInstallNoOutput"] = "The installer produced no output.";
                d["DlLoaderNoVersion"] = "This Minecraft version has no available {0} version.";
                d["DlInstallException"] = "Install exception";
                d["DlHandleLoaderDirFailed"] = "Failed to handle loader directory";
                d["DlLoaderProcessFailed"] = "Loader process failed";
                d["DlLoaderInstallFailed"] = "{0} auto install failed, please install manually.";
                d["DlLoaderDirNotFound"] = "{0} install succeeded but version directory not found.\nScanned: {1}\nPlease check BCL log.";
                d["DlNoForgeVersion"] = "No Forge version available";
                d["DlDownloadFailed"] = "Download failed";
                d["DlInstanceDone"] = "✅ {0} download complete";
                d["DlInstanceDoneMsg"] = "🎉 Instance {0} downloaded!\nFind it in \"Select Version\".";

                d["TcBack"] = "Back";
                d["TcStatusPrefix"] = "Status";
                d["TcErrorPrefix"] = "Error";
                d["TcStatusIdle"] = "Status: Idle";
                d["TcStatusWaiting"] = "Waiting";
                d["TcStatusHostScanning"] = "Host scanning";
                d["TcStatusHostStarting"] = "Host starting";
                d["TcStatusHostOk"] = "Host ready";
                d["TcStatusGuestConnecting"] = "Guest connecting";
                d["TcStatusGuestStarting"] = "Guest starting";
                d["TcStatusGuestOk"] = "Guest ready";
                d["TcStatusException"] = "Error";
                d["TcStatusStopped"] = "Stopped";
                d["TcTipError"] = " Error occurred, please check the log below.";

                d["TsCreateRoom"] = "Create Room";
                d["TsCreateRoomDesc"] = "Invite friends to your single player world.";
                d["TsJoinRoom"] = "Join Room";
                d["TsJoinRoomDesc"] = "Enter the invite code to join a friend's room.";
                d["TsPoweredBy"] = "Powered by Terracotta";
                d["TsNotFound"] = "Terracotta core not detected";
                d["TsDownloadHint"] = @"The core is not bundled with the launcher. Click below to download, or put terracotta.exe in libs\terracotta\";
                d["TsDownload"] = "Download Terracotta";
                d["TsDownloading"] = "Downloading...";
                d["TsGithubTip"] = " Use an accelerator if GitHub is slow";
                d["TsConnecting"] = "Connecting to download server...";
                d["TsNotInstalled"] = "Terracotta core not installed, please download first.";
                d["TsNotInstalledTitle"] = "Download first";

                d["ThTitle"] = "Create Host Room";
                d["ThCreateRoom"] = "Create Room";
                d["ThStopRoom"] = "Stop Online";
                d["ThCopy"] = "Copy";
                d["ThTipDefault"] = "After clicking Create Room, open your LAN world in Minecraft (ESC → Open to LAN).";
                d["ThTipWaiting"] = "After clicking Create Room, open your LAN world in Minecraft (ESC → Open to LAN).";
                d["ThTipScanning"] = " Scanning LAN world... Open your LAN world in Minecraft (ESC → Open to LAN)!";
                d["ThTipStarting"] = " World found, establishing P2P channel...";
                d["ThTipReady"] = " Room ready! Copy the invite code and send it to your friend.";
                d["ThTipStopped"] = " Online stopped. Click Create Room to restart.";
                d["ThPlayers"] = "Joined players";
                d["ThPlayersEmpty"] = "No players yet";
                d["ThTipCreating"] = " Starting Terracotta... Open your LAN world in Minecraft (ESC → Open to LAN)!";
                d["ThRoomCodeLabel"] = "Room code";
                d["ThCopyOk"] = "Copied!";
                d["ThCopyFailed"] = "Copy failed";

                d["TgTitle"] = "Join Online Room";
                d["TgInviteCode"] = "Invite Code";
                d["TgJoinRoom"] = "Join Room";
                d["TgTipDefault"] = "Enter the invite code from the host and click Join Room.";
                d["TgTipWaiting"] = "Enter the invite code from the host and click Join Room.";
                d["TgTipConnecting"] = " Connecting to host, please wait...";
                d["TgTipStarting"] = " Connected, starting Minecraft world...";
                d["TgTipReady"] = " Connected to the host's room! Open Minecraft to see the LAN world.";
                d["TgInviteCodeEmpty"] = "Please enter invite code";

                d["TcCoreNotFound"] = "Terracotta core not found. Please set the 'Multiplayer core path' on the Settings page.";
                d["TcErrInviteCodeEmpty"] = "Invite code cannot be empty";
                d["TcErrProbeTimeout"] = "Could not detect the Terracotta HTTP port ({0}s timeout).";
                d["TcErrCannotConnectHost"] = "Cannot connect to host";
                d["TcErrHostReset"] = "Host connection was reset";
                d["TcErrGuestEasytierCrash"] = "Guest-side Easytier crashed";
                d["TcErrHostEasytierCrash"] = "Host-side Easytier crashed";
                d["TcErrCannotConnectMc"] = "Failed to connect to Minecraft after 3 attempts";
                d["TcErrScaffoldInvalid"] = "Scaffold returned an invalid response";
                d["TcErrUnknown"] = "Unknown error (type={0})";

                d["ConsoleTitle"] = "BCL Logs";
                d["ConsoleAutoScroll"] = "Auto scroll";
                d["ConsoleCopyAll"] = "Copy all";
                d["ConsoleExport"] = "Export log";
                d["ConsoleClear"] = "Clear";
                d["ConsoleCopiedTitle"] = "Tip";
                d["ConsoleCopiedMsg"] = "Log copied to clipboard";
                d["ConsoleExportDialogTitle"] = "Export Log";
                d["ConsoleExportFilter"] = "Text file (*.txt)|*.txt|All files (*.*)|*.*";
                d["ConsoleExportOkTitle"] = "Export successful";
                d["ConsoleExportOkMsg"] = "Log exported to:\n{0}";
                d["ConsoleExportFailTitle"] = "Error";
                d["ConsoleExportFailMsg"] = "Export failed: {0}";

                d["MpNavHelp"] = "Help";
                d["MpNavAbout"] = "About & Credits";
                d["MpNavFeedback"] = "Feedback";
                d["MpNavUpdate"] = "Update";
                d["MpNavConsole"] = "Logs";

                d["MpHNoResult"] = "No matching content found";
                d["MpHGuide"] = "Guides";
                d["MpHMcTutorialTitle"] = "Minecraft Tutorial";
                d["MpHMcTutorialDesc"] = "Community-written Minecraft tutorials";
                d["MpHMcSection"] = "Minecraft";
                d["MpHMcOfficialTitle"] = "Minecraft Official Site";
                d["MpHMcOfficialDesc"] = "Minecraft official website";
                d["MpHMcCnTitle"] = "Minecraft China";
                d["MpHMcCnDesc"] = "Minecraft China official website";
                d["MpHWikiSection"] = "Wiki";
                d["MpHWikiDesc"] = "Minecraft Chinese encyclopedia";
                d["MpHLauncherSection"] = "Launcher";

                d["MpHLauncherSelectVersion"] = "Select game version";
                d["MpHLauncherSelectVersionBody1"] = "Choose the game version to launch on the Settings page.";
                d["MpHLauncherSelectVersionBody2"] = "If the list is empty, go to the Download page and install one first.";

                d["MpHLauncherJava"] = "Configure Java";
                d["MpHLauncherJavaBody1"] = "The launcher scans installed Java runtimes and matches one by game version.";
                d["MpHLauncherJavaBody2"] = "You can also switch to Manual selection to specify a Java path, useful for portable Java.";

                d["MpHLauncherMemory"] = "Memory allocation";
                d["MpHLauncherMemoryBody1"] = "By default the launcher allocates 1 GB to 4 GB, enough for daily play.";
                d["MpHLauncherMemoryBody2"] = "If you use many mods, raise the value in launch options.";

                d["MpHLauncherFail"] = "What if launch fails?";
                d["MpHLauncherFailBody1"] = "First check More → Logs for detailed error info.";
                d["MpHLauncherFailBody2"] = "Common causes: Java version mismatch, missing core files, outdated GPU drivers.";
                d["MpHLauncherFailBody3"] = "You can also send logs to the author via More → Feedback.";
                d["MpHFeatAccount"] = "Account Management";
                d["MpHFeatAccountBody"] = "Click the avatar at the top-right to open the account menu: click an entry to switch accounts (hover to see its email), and create (offline / Microsoft / unified pass / external login), delete, or import & export .lg files. Exported files are DPAPI-encrypted and can only be imported by the current Windows user.";
                d["MpHFeatMicrosoft"] = "Microsoft Sign-In";
                d["MpHFeatMicrosoftBody"] = "Requires a Mojang-approved Azure application: submit an AppID review via the official link (reviewed once a week), then put the client_id into MsaClientId in bcl_config.json next to the launcher — no code changes needed. Until approval, use unified pass or external login instead.";
                d["MpHFeatMsLink"] = "Open the official approval form";
                d["MpHFeatDownload"] = "Download & Install";
                d["MpHFeatDownloadBody"] = "One-click install for Vanilla, Fabric, Quilt, Forge, NeoForge and OptiFine, accelerated by the BMCLAPI mirror. Failed installs show the installer log tail and the full log path for troubleshooting.";
                d["MpHFeatTerracotta"] = "Terracotta Multiplayer";
                d["MpHFeatTerracottaBody"] = "Create a room and share the invite code, or join with a code; your current account name is attached automatically. Open to LAN in-game (ESC → Open to LAN), and joined players appear on the room card in real time.";
                d["MpHFeatPersonalize"] = "Personalization";
                d["MpHFeatPersonalizeBody"] = "Background image / video with panel blur, desktop floating ball, background music, and font selection (system default or imported fonts, applied live).";
                d["MpHFeatGameSet"] = "Game Settings";
                d["MpHFeatGameSetBody"] = "Five window modes: default / maximized / fullscreen / custom / match launcher; custom title bar and corner label; launcher behavior after start; process priority. The game language follows the launcher language (en → en_us, zh → zh_cn).";
                d["MpHFeatMisc"] = "Terminal & Updates";
                d["MpHFeatMiscBody"] = "The Terminal page shows launcher and game logs in real time and exports them; the Update page checks for new versions, and the update policy (notify / auto) is switched in Settings → Other.";

                d["MpHPersonalizeSection"] = "Personalize";
                d["MpHPersonalizeAccount"] = "Account & Avatar";
                d["MpHPersonalizeAccountBody1"] = "Premium account avatars are fetched from Mojang servers automatically.";
                d["MpHPersonalizeAccountBody2"] = "Offline accounts use the default Steve/Alex avatar; authlib injector accounts fetch from the skin site.";

                d["MpHPersonalizeConfig"] = "Config file location";
                d["MpHPersonalizeConfigBody1"] = "Account data: ";
                d["MpHPersonalizeConfigBody2"] = "Launcher config: ";
                d["MpHPersonalizeConfigBody3"] = "Both are stored next to the launcher and preserved when updating.";

                d["MpHPersonalizeMultiAccount"] = "Multi-account";
                d["MpHPersonalizeMultiAccountBody1"] = "Click the avatar in the top-right corner to manage multiple accounts.";
                d["MpHPersonalizeMultiAccountBody2"] = "Supports Offline / Microsoft / Unified Pass / Authlib Injector.";

                d["MpAboutTitle"] = "About";
                d["MpAboutDeveloperDesc"] = "Developer of Basic Craft Launcher";
                d["MpThanksTitle"] = "Special Thanks";
                d["MpThanksAwaEricDesc"] = "Provided Terracotta multiplayer documentation";
                d["MpThanksModrinthDesc"] = "Provided download resources";
                d["MpThanksFontAwesomeDesc"] = "Provided the icons";
                d["MpThanksCurseForgeDesc"] = "Provided download resources";
                d["MpThanksCodeDesc"] = "Contributed to code editing";
                d["MpThanksTerracottaName"] = "Terracotta Multiplayer";
                d["MpThanksTerracottaDesc"] = "Provided multiplayer feature";
                d["MpThanksStarLightDesc"] = "Provided NuGet launcher core";
                d["MpViewDoc"] = "View docs";
                d["MpOpenLink"] = "Open link";

                d["MpFeedbackContact"] = "Contact";
                d["MpFeedbackIntro"] = "Found a problem or have a suggestion? Feel free to contact the author. Please include: launcher version, OS, steps to reproduce, and log files (logs folder).";
                d["MpFeedbackEmail"] = "Email";
                d["MpFeedbackSendEmail"] = "Send email";
                d["MpFeedbackGithubDesc"] = "Submit issues or suggestions";
                d["MpFeedbackQQ"] = "QQ Group";
                d["MpFeedbackQQDesc"] = "Join the group, ID: 1124847329";
                d["MpFeedbackCopyQQ"] = "Copy group ID";
                d["MpFeedbackQQCopied"] = "Group ID copied to clipboard";

                d["MpUpdateCurrent"] = "Current version";
                d["MpUpdateCheck"] = "Check for updates";
                d["MpUpdateChecking"] = "Checking...";
                d["MpUpdateModeTitle"] = "Update mode";
                d["MpUpdateModeAuto"] = "Update automatically (always current)";
                d["MpUpdateModeAutoDesc"] = "New versions download and install quietly in the background. You'll see a notice the next time the launcher opens.";
                d["MpUpdateModeNotify"] = "Tell me when a new version is available";
                d["MpUpdateModeNotifyDesc"] = "Checks once after startup. If a new version exists, it asks whether to update now - nothing is installed silently.";
                d["MpUpdateConnecting"] = "Checking for updates...";
                d["MpUpdateNoZip"] = "\n\n(No zip package found, manual download only)";
                d["MpUpdateFound"] = "New version found: {0}\nCurrent version: v{1}{2}";
                d["MpUpdateLatest"] = "Already up to date (v{0})";
                d["MpUpdateFailed"] = "Check failed: {0}\n\n(Please enable an accelerator)";
                d["MpUpdateNow"] = "Update now";
                d["MpUpdateManual"] = "Manual download";
                d["MpUpdateNoAutoPkg"] = "No auto-update package found, please download manually.";
                d["MpUpdateConfirmTitle"] = "Auto Update";
                d["MpUpdateConfirmBody"] = "Auto update will start now.\n\nSteps:\n1. Download update package\n2. Launcher closes automatically\n3. Files overwritten and relaunched\n\nDo not shut down or lose power during the update.\n\nContinue?";

                d["MpConsoleAutoOpen"] = "Auto open on start";
                d["MpConsoleNewWindow"] = "Open in new window";
                d["MpOpenConsoleFail"] = "Cannot open log window: {0}";

                d["UpDownloading"] = "Downloading update package...";
                d["UpDownloadingPct"] = "Downloading {0:F1}%  ({1} / {2})";
                d["UpDownloadingSize"] = "Downloading {0}";
                d["UpExtracting"] = "Extracting...";
                d["UpPreparingScript"] = "Preparing update script...";
                d["UpLaunching"] = "Launching updater...";
                d["UpClosing"] = "Closing launcher...";
                d["UpFailedTitle"] = "Update Failed";
                d["UpFailedBody"] = "Auto update failed: {0}\n\nPlease download the package manually.";

                d["AccountMgrTitle"] = "Account Manager";
                d["AccNewAccount"] = "New Account";
                d["AccMenuDelete"] = "Delete Account";
                d["AccMenuDeleteCurrent"] = "Delete current account ({0})";
                d["AccMenuDeleteOthers"] = "Delete other accounts";
                d["AccDeleteConfirm"] = "Delete account {0}?\nThis cannot be undone.";
                d["AccMenuImport"] = "Import Accounts";
                d["AccMenuExport"] = "Export Accounts";
                d["AccImportEmpty"] = "The account file is empty or cannot be parsed.";
                d["AccImportNone"] = "No new accounts: all entries in the file already exist.";
                d["AccExportEmpty"] = "There are no accounts to export.";
                d["AccountTypeOffline"] = "Offline Account";
                d["AccountTypeMicrosoft"] = "Microsoft Account";
                d["AccountTypeNide8"] = "Unified Pass";
                d["AccountTypeYggdrasil"] = "External Login";
                d["AccountMgrCreate"] = "Create";
                d["AccountMgrDelete"] = "Delete";
                d["AccountMgrSelect"] = "Select";
                d["AccountMgrExport"] = "Export";
                d["AccountMgrImport"] = "Import";
                d["AccountMgrExportDialogTitle"] = "Export Account Config";
                d["AccountMgrImportDialogTitle"] = "Import Account Config";
                d["AccountMgrFileFilter"] = "Launcher account file (*.lg)|*.lg";
                d["AccountMgrExportOk"] = "Export successful!";
                d["AccountMgrExportFail"] = "Export failed: {0}";
                d["AccountMgrImportOk"] = "Import successful!";
                d["AccountMgrImportFail"] = "Import failed: {0}";
                d["AccountMgrNoSelection"] = "Please select an account first.";
                d["AccountMgrMsLoginTitle"] = "Microsoft Login";
                d["AccountMgrMsLoginMsg"] = "Please visit {0} and enter the user code: {1}\n(copied to clipboard)";
                d["AccountMgrMsLoginFail"] = "Microsoft login failed: {0}";
                d["AccountMgrMsBlocked"] =
                    "Microsoft login is unavailable (not a launcher fault).\n\n" +
                    "The login chain (OAuth → Xbox Live → XSTS) works; it fails at the last step: " +
                    "403 Invalid app registration — the Azure app registration behind this client_id " +
                    "is not authorized for Minecraft authentication services.\n\n" +
                    "Official application channel (same as the link in Technical details): " +
                    "https://aka.ms/AppRegInfo\n" +
                    "Submit your own Azure app for approval; once approved, put its client_id into " +
                    "MsaClientId in bcl_config.json next to the launcher — no code changes needed.\n\n" +
                    "In the meantime, sign in with a unified-pass / external login service instead.\n\n" +
                    "Technical details: {0}";
                d["AccountMgrLoginFail"] = "Login failed: {0}";

                d["AccountDialogPlayerId"] = "Player ID";
                d["AccountDialogEmail"] = "Email (optional)";
                d["AccountDialogPassword"] = "Password";
                d["AccountDialogServerId"] = "Server ID";
                d["AccountDialogOk"] = "OK";
                d["AccountDialogCancel"] = "Cancel";

                d["OfflineDialogTitle"] = "Create Offline Account";
                d["OfflinePlayerName"] = "Player Name";
                d["OfflineWarningText"] = "If the player name contains characters other than letters, digits or underscores, you may be unable to join Minecraft 1.18+ worlds!";
                d["OfflineSkinModel"] = "Skin Model";
                d["OfflineNameRequired"] = "Player name cannot be empty";

                d["Nide8DialogTitle"] = "Create Unified Pass Account";
                d["Nide8FieldsRequired"] = "Player ID, Password and Server ID cannot be empty";

                d["YggDialogTitle"] = "Create External Login Account";
                d["YggAuthUrl"] = "Auth URL";
                d["YggFieldsRequired"] = "Player ID, Password and Auth URL cannot be empty";

                d["SetBgVideo"] = "Video";
                d["SetVideoOptions"] = "Video Options";
                d["SetVideoPath"] = "Video path";
                d["SetVideoSound"] = "Play video sound";
                d["SetChooseVideoTitle"] = "Select background video";
                d["SetVideoFilter"] = "Video files|*.mp4;*.wmv;*.avi;*.mov;*.m4v|All files|*.*";

                d["SetVideoOpacity"] = "Video opacity";
                d["SetVideoBlur"] = "Video blur";
                d["SetVideoVolume"] = "Video volume";

                // ★ 字体资源市场
                d["FontMarketTitle"] = "Font Market";
                d["FontMarketPublish"] = "Publish Font";
                d["FontMarketDoc"] = "Font creation docs";
                d["FontMarketRefresh"] = "Refresh";
                d["FontMarketEmpty"] = "No fonts published yet";
                d["SetFontMarketOpen"] = "Font Market";
                d["SetFontImportZip"] = "Import Font (.zip)";
                d["SetFontCustomGroup"] = "Custom fonts";
                d["SetFontCustomEmpty"] = "No fonts installed yet — download from the Font Market or import a .zip";
                d["SetFontDelete"] = "Remove from font library";

                // ★ 发布字体
                d["FontPublishTitle"] = "Publish Font";
                d["FontPublishEditTitle"] = "Edit Font";
                d["FontPublishUpdate"] = "Update";
                d["FontPublishFile"] = "Font package (zip)";
                d["FontPublishUpload"] = "Publish";
                d["FontPublishDoc"] = "Docs";
                d["FontPublishFormatBody"] = "Zip root must contain:\n· pack*.txt (name=, version=, description=)\n· pack cover image\n· assets/ttf/ (*.ttf / *.otf font files)\n· assets/pack.../ (preview images, optional)";

                // ★ 字体详情
                d["FontDetailDownload"] = "Download & Install";
                d["FontDetailEdit"] = "Edit";
                d["FontDetailUnpublish"] = "Unpublish";
                d["FontDetailInstalledHint"] = "Already in your local font library; downloading again will overwrite it.";
                d["FontDetailInstallOk"] = "\"{0}\" was added to your font library!\nApply it as the launcher font now?";
                d["FontDetailApplied"] = "Switched! You can change back anytime in Settings → Personalize → Font.";

                // ★ 种子地图
                d["MpNavSeed"] = "Seed Map";
                d["SeedIntro"] = "Pick a version, choose one of its saves — the seed map below loads automatically. The map is drawn natively by the launcher (no web page, works offline).";
                d["SeedStep1"] = "1. Select a version";
                d["SeedStep2"] = "Select a save";
                d["SeedStep3"] = "Seed";
                d["SeedRefresh"] = "Refresh";
                d["SeedNoVersions"] = "No versions installed. Download a version first.";
                d["SeedNoSaves"] = "No saves found for this version.";
                d["SeedLabel"] = "SEED";
                d["SeedWorldName"] = "World";
                d["SeedGenerator"] = "Generator";
                d["SeedSpawn"] = "Spawn";
                d["SeedGameVersion"] = "Game version";
                d["SeedCopy"] = "Copy Seed";
                d["SeedOpenFolder"] = "Open Save Folder";
                d["SeedDimOverworld"] = "Overworld";
                d["SeedDimNether"] = "The Nether";
                d["SeedDimEnd"] = "The End";
                d["SeedMapHint"] = "Select a save to load its seed map here.\nYou can also type any seed and press Enter.\nDrag to pan, scroll to zoom, right-click to add a marker.";
                d["SeedMapGrid"] = "Chunk grid";
                d["SeedMapSlime"] = "Slime chunks";
                d["SeedMapClearMarkers"] = "Clear markers";
                d["SeedMapJump"] = "Go";
                d["SeedMapZoomIn"] = "Zoom in";
                d["SeedMapZoomOut"] = "Zoom out";
                d["SeedMapTooFar"] = "缩得太小了 —— 史莱姆区块在这一层不显示（放大可见）。";
                d["SeedMapMarkerAdd"] = "Add marker here";
                d["SeedMapMarkerCopy"] = "Copy coordinates";
                d["SeedMapMarkerCenter"] = "Center here";
                d["SeedJumpInvalid"] = "Bad coordinate format — enter whole numbers (negative is fine).";
                d["SeedCursorFmt"] = "X {0}   Z {1}    chunk {2}, {3}";
                d["SeedTip"] = "Enter this seed when creating a new world to generate the same terrain. Negative seeds are normal — copy them as-is.";
                d["SeedSourceGlobal"] = "Global saves";
                d["SeedSourceVersion"] = "This version's saves";
                d["SeedLoadFail"] = "Load failed: {0}";
                d["SeedReadFail"] = "Failed to read seed: {0}";
                d["SeedNoLevelDat"] = "This save has no level.dat (the world may never have been entered, or the save is corrupt).";
                d["SeedCopied"] = "Copied!";
                d["SeedCopyFail"] = "Copy failed: {0}";
                d["SeedOpenFolderFail"] = "Failed to open folder: {0}";

                // ★ 种子地图：Chunkbase 风格控制条 / Features 抽屉 / 底部控制行
                d["SeedDimLabel"] = "DIMENSION";
                d["SeedRandom"] = "Random";
                d["SeedRandomTip"] = "Random seed (r)";
                d["SeedFeatures"] = "Features:";
                d["SeedMapBiomes"] = "Biomes";
                d["SeedMapTerrain"] = "Terrain";
                d["SeedMapStructures"] = "Structures";
                d["SeedMapGridLines"] = "Grid Lines";
                d["SeedMapJumpGo"] = "Go!";
                d["SeedFtVillage"] = "Village";
                d["SeedFtAncientCity"] = "Ancient City";
                d["SeedFtStronghold"] = "Stronghold";
                d["SeedFtMonument"] = "Monument";
                d["SeedFtMansion"] = "Mansion";
                d["SeedFtOutpost"] = "Outpost";
                d["SeedFtMineshaft"] = "Mineshaft";
                d["SeedFtDungeon"] = "Dungeon";
                d["SeedFtDesertTemple"] = "Desert Temple";
                d["SeedFtJungleTemple"] = "Jungle Temple";
                d["SeedFtWitchHut"] = "Witch Hut";
                d["SeedFtIgloo"] = "Igloo";
                d["SeedFtShipwreck"] = "Shipwreck";
                d["SeedFtBuriedTreasure"] = "Treasure";
                d["SeedFtOceanRuin"] = "Ocean Ruins";
                d["SeedFtRuinedPortal"] = "Ruined Portal";
                d["SeedFtTrialChamber"] = "Trial Chamber";
                d["SeedFtTrailRuins"] = "Trail Ruins";
                d["SeedFtFossil"] = "Fossil";
                d["SeedFtGeode"] = "Geode";

                // ★ 登录 / 注册 / 资料
                d["LoginTitle"] = "Sign in to Market";
                d["LoginTabQq"] = "QQ";
                d["LoginTabEmail"] = "Email";
                d["LoginQqNumber"] = "QQ Number";
                d["LoginNicknameHint"] = "Nickname (only for first-time registration)";
                d["LoginEmailCode"] = "Email Code";
                d["LoginSendCode"] = "Send Code";
                d["LoginSubmit"] = "Sign in / Register";
                d["LoginQqTip"] = "Everyone must enter the email code. Fill in the QQ number (and a nickname if this is your first time), then click Send Code and enter the code you receive.";
                d["LoginEmail"] = "Email";
                d["LoginPassword"] = "Password";
                d["LoginBtnLogin"] = "Sign in";
                d["LoginNoAccount"] = "No account yet? ";
                d["LoginGoRegister"] = "Register now";
                d["LoginErrQqInvalid"] = "Please enter a valid QQ number.";
                d["LoginErrEmpty"] = "Please enter email and password.";
                d["LoginErrEmailInvalid"] = "Please enter a valid email.";
                d["LoginCodeSent"] = "Code sent to {0}. Check your inbox (and spam).";

                d["RegisterTitle"] = "Create Account";
                d["RegisterName"] = "Nickname *";
                d["RegisterEmail"] = "Email *";
                d["RegisterEmailCode"] = "Email Code *";
                d["RegisterPassword"] = "Password *";
                d["RegisterConfirm"] = "Confirm Password *";
                d["RegisterAvatarHint"] = "Avatar (optional, max 500 KB)";
                d["RegisterPickAvatar"] = "Pick Local Image";
                d["RegisterNoFile"] = "Not selected";
                d["RegisterBio"] = "Bio (optional)";
                d["RegisterCancel"] = "Cancel";
                d["RegisterSubmit"] = "Register & Sign in";

                d["ProfileTitle"] = "Edit Profile";
                d["ProfileEmailReadOnly"] = "Email (read-only)";
                d["ProfileNewPwd"] = "New Password (leave blank to keep)";
                d["ProfileSave"] = "Save";
                d["ProfileCurrentAvatar"] = "Current avatar";
                d["ProfileCurrentAvatarLocal"] = "Current avatar (local)";

                d["WidgetMenuEditProfile"] = "Edit Profile";
                d["WidgetMenuChangeName"] = "Change Nickname";
                d["WidgetMenuLogout"] = "Sign out";
                d["WidgetMenuDeleteAccount"] = "Delete Account";
                d["WidgetDeleteAccountTitle"] = "Delete Account";
                d["WidgetDeleteAccountConfirm"] = "⚠️ Delete this account?\n\nThis cannot be undone:\n· The account will be permanently removed from the server\n· Nickname, avatar, and bio will be erased\n· The same QQ/email can be re-registered as a new account\n\nContinue?";
                d["WidgetDeleteAccountConfirm2"] = "Final confirmation: really delete?";
                d["WidgetDeleteAccountDone"] = "Account deleted.";

                d["WidgetNeedLogin"] = "Please sign in first.";
                d["QqNameDialogPrompt"] = "New nickname:";
                d["CommonOk"] = "OK";
                d["CommonCancel"] = "Cancel";
                d["CommonPrompt"] = "Notice";
                d["CommonConfirm"] = "OK";
                d["CommonLoading"] = "Loading";
                d["CommonEmpty"] = "(empty)";
                d["CommonUnknown"] = "Unknown";
                d["DlgTitle"] = "Notice";
                d["DlgOk"] = "OK";
                d["DlgCancel"] = "Cancel";
                d["DlgYes"] = "Yes";
                d["DlgNo"] = "No";
                d["VerSetFolderAdd"] = "Add .minecraft\nfolder";
                d["VerSetFolderTitle"] = ".minecraft folder";
                d["VerSetFolderPickerTitle"] = "Select .minecraft folder";
                d["VerSetFolderNoVersions"] = "This folder has no versions directory yet; versions will show up here after you download or install one.";
                d["VerSetFolderRemove"] = "Remove from list";
                d["VerSetFolderRemoveConfirm"] = "Remove \"{0}\" from the sidebar list?\n\nThis only removes it from the list; the folder on disk is left untouched.";
                d["VerSetFolderAtLeastOne"] = "Keep at least one game folder in the sidebar.";
                d["AppFatalTitle"] = "Fatal error";
                d["AppUiErrorTitle"] = "Application error";
                d["AppUiErrorBody"] = "Unhandled UI exception: {0}\n\n{1}";
                d["AppFatalBody"] = "Fatal global exception: {0}\n\n{1}";
                d["AppImportEmpty"] = "Import failed: the file is empty.";
                d["AppUpdatedTitle"] = "Update complete";
                d["AppUpdatedBody"] = "Basic Craft Launcher has been updated to {0}";
                d["AppUpdatedFrom"] = "\n\nUpdated from {0}";
                d["AppImportOkTitle"] = "Import complete";
                d["AppImportOkBody"] = "Imported {0} account(s).";
                d["AppImportFailBody"] = "Import failed: {0}";
                d["AppLgFileDesc"] = "BCL Launcher account file";

                // ★ 版本设置
                d["HomeVersionSettings"] = "Version Settings";
                d["HomeWaitGameWindow"] = "Waiting for the game window to open...";
                d["DdGameLabel"] = "Vanilla game";
                d["DdDescNone"] = "No description.";
                d["DdLoadingInfo"] = "Loading resource info...";
                d["DdLoaders"] = "Loaders:";
                d["DdLoadersNone"] = "(none)";
                d["DdGameVersionLabel"] = "Game version";
                d["DdModVersionLabel"] = "Mod version";
                d["DdLoaderLabel"] = "Loader";
                d["DdInstanceLabel"] = "Instance name";
                d["DdDownload"] = "Download";
                d["DdDownloading"] = "Downloading...";
                d["DdDownloadDone"] = "Download complete";
                d["DdDownloadFail"] = "Download failed";
                d["DdNoModVersion"] = "No mod version available for this game version";
                d["DdNameEmpty"] = "Instance name cannot be empty.";
                d["DmTitle"] = "Download Manager";
                d["DmEmpty"] = "No download tasks";
                d["DmClearFinished"] = "Clear finished";
                d["DmRemove"] = "Remove";
                d["DmWaiting"] = "Waiting";
                d["DlFloatTitle"] = "Downloading";
                d["DlFloatCount"] = "{0} tasks";
                d["DmDone"] = "Completed";
                d["DmFailed"] = "Failed";
                d["DmGameDownload"] = "Game download";
                d["DmUpdaterTitle"] = "Launcher update";
                d["DdQueued"] = "Added to download manager";

                // ★ 前置模组（依赖）
                d["DdDepTitle"] = "Required mods";
                d["DdDepIntro"] = "\"{0}\" needs the following mods. Download and install them first.";
                d["DdDepRequired"] = "Required";
                d["DdDepOptional"] = "Optional";
                d["DdDepNone"] = "No dependencies";
                d["DdDepSkip"] = "Download this one anyway";
                d["DdDepClose"] = "Close";
                d["VerSetTitle"] = "Version Settings";
                d["VerSetBack"] = "Back";
                d["VerSetNavGame"] = "Game";
                d["VerSetNavSettings"] = "Settings";
                d["VerSetNavMods"] = "Mods";
                d["VerSetNavSaves"] = "Saves";
                d["VerSetOpenFolder"] = "Version Folder";
                d["VerSetNoVersion"] = "No game version selected yet. Pick one with \"Select Version\" first.";
                d["VerSetVanilla"] = "Vanilla / unknown loader";
                d["VerSetPersonalize"] = "Personalize";
                d["VerSetVersionName"] = "Version name";
                d["VerSetVersionDesc"] = "Description";
                d["VerSetShortcuts"] = "Shortcuts";
                d["VerSetVersionFolder"] = "Version Folder";
                d["VerSetSavesFolder"] = "Saves Folder";
                d["VerSetModsFolder"] = "Mods Folder";
                d["VerSetAdvanced"] = "Advanced";
                d["VerSetExportScript"] = "Export Launch Script";
                d["VerSetExportScriptFilter"] = "Batch file (*.bat)|*.bat|All files (*.*)|*.*";
                d["VerSetRepairFiles"] = "Verify Files";
                d["VerSetDeleteVersion"] = "Delete Version";
                d["VerSetFolderMissing"] = "Folder does not exist:";
                d["VerSetExportDone"] = "Exported to:";
                d["VerSetRepairing"] = "Verifying core files...";
                d["VerSetRepairDone"] = "Core file check finished.";
                d["VerSetDeleteCurrent"] = "This version is currently in use and cannot be deleted. Switch to another version first.";
                d["VerSetDeleteConfirm"] = "Delete version \"{0}\"?\n\nThis removes the whole version folder and cannot be undone.";
                d["VerSetDeleteConfirmCurrent"] = "Delete version \"{0}\"?\n\nThis is the currently selected version; the launcher will switch to another version automatically after deletion.\nThe whole version folder will be removed and this cannot be undone.";
                d["VerSetDeleteDone"] = "Version deleted.";
                d["VerSetSettingsTip"] = "These options are shared with Settings → Game; changes here apply immediately.";
                d["VerSetRefresh"] = "Refresh";
                d["VerSetOpen"] = "Open";
                d["VerSetModSearchHint"] = "Search mods...";
                d["VerSetModCount"] = "{0} mod(s)";
                d["VerSetModScanning"] = "Scanning mods...";
                d["VerSetModIcons"] = "Fetching mod icons...";
                d["VerSetModEmpty"] = "No mods in this version's mods folder yet";
                d["VerSetModNoMatch"] = "No matching mods";
                d["VerSetModOpenFolder"] = "Open containing folder";
                d["VerSetModDelete"] = "Delete";
                d["VerSetModDeleteConfirm"] = "Delete \"{0}\"?";
                d["VerSetSaveEmpty"] = "No saves yet";
                d["VerSetSaveModified"] = "Last modified: {0}";
                d["SetMemory"] = "Memory";
                d["SetMaxMemory"] = "Maximum memory";
                d["SetGameWindowSize"] = "Game window size";
                d["VerSetNavResourcePacks"] = "Resource Packs";
                d["VerSetNavShaderPacks"] = "Shaders";
                d["VerSetResourcePacksFolder"] = "Resource Packs Folder";
                d["VerSetShaderPacksFolder"] = "Shaders Folder";
                d["VerSetPackEmpty"] = "Nothing here yet";
                d["VerSetPackFolder"] = "Folder";
            }
            // ==================== 中文（zh-CN）开始 ====================
            else
            {
                d["UpDownloadingPct"] = "正在下载 {0:F1}%  ({1} / {2})";
                d["UpDownloadingSize"] = "正在下载 {0}";
                d["UpFailedTitle"] = "更新失败";
                d["UpFailedBody"] = "自动更新失败：{0}\n\n请手动下载更新包。";
                d["TabHome"] = "主页";
                d["TabDownload"] = "下载";
                d["TabOnline"] = "联机";
                d["TabSettings"] = "设置";
                d["TabMore"] = "更多";
                d["UserNotLoggedIn"] = "未登录";

                d["NavGame"] = "游戏";
                d["NavOnline"] = "联机";
                d["NavPersonalize"] = "个性化";
                d["NavOther"] = "其他";

                d["SetGameLaunchOptions"] = "启动选项";
                d["SetVersionIsolation"] = "默认版本隔离";
                d["SetVerIsoOff"] = "关闭";
                d["SetVerIsoMod"] = "隔离可安装 Mod 的版本";
                d["SetVerIsoNonRelease"] = "隔离非正式版";
                d["SetVerIsoModNonRelease"] = "隔离可安装 Mod 的版本与非正式版";
                d["SetVerIsoAll"] = "隔离所有版本";

                d["SetWindowTitle"] = "游戏窗口标题";
                d["SetDefaultPlaceholder"] = "默认";
                d["SetCustomInfo"] = "自定义信息";
                d["SetLauncherVisibility"] = "启动器可见性";
                d["SetVisClose"] = "游戏启动后立即关闭";
                d["SetVisHideClose"] = "游戏启动后隐藏，游戏退出后自动关闭";
                d["SetVisHideReopen"] = "游戏启动后隐藏，游戏退出后重新打开";
                d["SetVisMinimize"] = "游戏启动后最小化";
                d["SetVisKeep"] = "游戏启动后仍保持不变";

                d["SetProcessPriority"] = "进程优先级";
                d["SetPrioLow"] = "低";
                d["SetPrioBelowNormal"] = "低于正常";
                d["SetPrioNormal"] = "中（平衡）";
                d["SetPrioAboveNormal"] = "高于正常";
                d["SetPrioHigh"] = "高";
                d["SetPrioRealtime"] = "实时";

                d["SetWindowSize"] = "窗口大小";
                d["SetWinFullscreen"] = "全屏";
                d["SetWinDefault"] = "默认";
                d["WidgetDownloading"] = "下载中...";
                d["TcErrProcessExited"] = "terracotta 进程已退出（参数: {0}），请检查 exe 版本是否正确";
                d["TcErrProcessExitedNoArg"] = "terracotta 进程已退出，请检查 exe 是否完整、版本是否兼容";
                d["SetWinMatchLauncher"] = "与启动器尺寸一致";
                d["SetWinCustom"] = "自定义尺寸";
                d["SetWinMaximized"] = "最大化";

                d["SetJavaSettings"] = "Java 设置";
                d["SetJavaAuto"] = "自动选择（根据游戏版本匹配最佳 Java）";
                d["SetJavaManual"] = "手动选择";
                d["SetJavaAutoTip"] = "将根据所选游戏版本自动匹配 Java。";
                d["SetJavaManualTipPrefix"] = "已指定：{0}";
                d["SetJavaManualTipNone"] = "请选择一个 Java。";
                d["SetJavaRescan"] = "重新扫描 Java";

                d["SetMemoryAlloc"] = "内存分配";
                d["SetMemoryAuto"] = "自动配置";
                d["SetMemoryCustom"] = "自定义";
                d["SetMemoryOptimize"] = "启动游戏前进行内存优化";
                d["SetMemoryUsedLabel"] = "已使用内存";
                d["SetMemoryGameAlloc"] = "游戏分配";

                d["SetMpOptions"] = "联机选项";
                d["SetMpCorePath"] = "联机核心路径";
                d["SetBrowse"] = "浏览";
                d["SetMpAutoDetect"] = "自动检测";
                d["SetMpReuseInstance"] = "启动时复用已运行的陶瓦实例";
                d["SetMpCloseOnExit"] = "游戏退出后自动关闭陶瓦进程";
                d["SetMpProbeTimeout"] = "探测超时（秒）";
                d["SetMpLog"] = "联机日志";

                d["SetBackground"] = "背景设置";
                d["SetFloatingTitle"] = "桌面悬浮球";
                d["SetFloatingDesc"] = "在桌面上显示一个可拖动的启动器图标，悬停即可启动游戏、选择版本或打开版本设置。";
                d["SetFloatingOn"] = "开启悬浮球";
                d["SetFloatingOff"] = "关闭悬浮球";
                d["SetFloatingTip"] = "把球拖到屏幕边缘会收纳成一条，鼠标悬停在条上即可唤回。";
                d["FloatLaunch"] = "启动游戏";
                d["FloatSelectVersion"] = "选择版本";
                d["FloatVersionSettings"] = "版本设置";
                d["FloatOpenWindow"] = "打开 BCL 窗口";
                d["FloatExit"] = "退出 BCL";
                d["SetFontTitle"] = "字体";
                d["SetFontDesc"] = "更换启动器界面字体，立即对所有窗口生效。";
                d["SetFontDefault"] = "系统默认";
                d["SetFontBcl"] = "阿里妈妈方圆体";
                d["SetFontWeightTitle"] = "字体粗细";
                d["SetFontWeightNormal"] = "正常";
                d["SetFontWeightBold"] = "粗体";
                d["SetBgDefault"] = "默认（白色）";
                d["SetBgColor"] = "自定义颜色";
                d["SetBgImage"] = "图片";
                d["SetImageOptions"] = "图片选项";
                d["SetImagePath"] = "图片路径";
                d["SetOpacity"] = "不透明度";
                d["SetBgBlur"] = "背景模糊";
                d["SetPanelEffects"] = "面板效果";
                d["SetPanelOpacity"] = "面板不透明度";
                d["SetPanelBlur"] = "面板模糊";
                d["SetPanelBlurTip"] = "面板模糊会实时渲染模糊位图，可能造成轻微性能损耗。滚动或切换页面时若有卡顿，建议调低此值。";
                d["SetHomeDisplay"] = "主页显示";
                d["SetHomeDefault"] = "显示默认主页";
                d["SetHomeWeb"] = "显示网页";
                d["SetHomeWebTip"] = "输入以 http:// 或 https:// 开头的网址，主页会使用 WebView2 直接嵌入显示。";
                d["SetBgm"] = "背景音乐";
                d["SetBgmFile"] = "音乐文件";
                d["SetVolume"] = "音量";
                d["SetBgmAutoPlay"] = "启动启动器时自动播放";
                d["SetBgmFormatTip"] = "支持 .mp3 / .wav / .wma / .m4a 等 Windows Media 格式。音量仅影响启动器，不影响系统音量。";
                d["SetResetDefault"] = "恢复默认";

                d["SetLanguage"] = "语言";
                d["SetUiLanguage"] = "界面语言";
                d["SetLangChinese"] = "中文（简体）";
                d["SetLangEnglish"] = "English";
                d["SetLangTip"] = "切换界面语言。Tab、侧栏、用户名会立即更新。";
                d["SetCommunity"] = "社区资源";
                d["SetFileNameFormat"] = "文件名格式";
                d["SetModManageStyle"] = "Mod 管理样式";
                d["SetModStyle1"] = "标题显示译名，详情显示文件名";
                d["SetModStyle2"] = "标题显示文件名，详情显示译名";
                d["SetModStyle3"] = "只显示译名";
                d["SetModStyle4"] = "只显示英文名";
                d["SetPreview"] = "预览";
                d["SetCommunityTip"] = "说明：create 是 Mod 的英文名（modid），机械动力是它的中文译名。文件名格式只在下载页保存 Mod 时生效。";

                d["SetChooseTerracottaTitle"] = "选择 terracotta.exe";
                d["SetTerracottaFilter"] = "terracotta.exe|terracotta.exe|可执行文件|*.exe|所有文件|*.*";
                d["SetChooseBgImageTitle"] = "选择背景图片";
                d["SetImageFilter"] = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*";
                d["SetChooseBgmTitle"] = "选择背景音乐文件";
                d["SetAudioFilter"] = "音频文件|*.mp3;*.wav;*.wma;*.m4a;*.aac;*.flac|所有文件|*.*";

                d["HomeReady"] = "就绪";
                d["HomeNotLoggedIn"] = "未登录";
                d["HomeLaunchGame"] = "启动游戏";
                d["HomeLaunching"] = "启动中...";
                d["HomeSelectVersion"] = "选择版本";
                d["HomeStatusLoadingAccount"] = "正在加载账户";
                d["HomeStatusLoginAccount"] = "正在登录账户";
                d["HomeStatusLaunching"] = "正在启动游戏";
                d["HomeStatusReady"] = "就绪";
                d["HomeStatusFailed"] = "启动失败";
                d["HomeStatusGameStarted"] = "游戏已启动";
                d["HomeStatusCheckVersion"] = "正在检查版本";
                d["HomeStatusWebLoading"] = "正在加载网页";
                d["HomeStatusWebLoaded"] = "加载完成";
                d["HomeStatusWebFailed"] = "加载失败";
                d["HomeCurrentVersion"] = "当前版本";
                d["HomeCurrentVersionNone"] = "当前版本：未选择";

                d["DlSideGame"] = "原版游戏";
                d["DlSideMod"] = "Mod模组";
                d["DlSideModpack"] = "整合包";
                d["DlSideResourcepack"] = "资源包";
                d["DlSideDatapack"] = "数据包";
                d["DlSideShader"] = "光影包";
                d["DlSideWorld"] = "世界";
                d["DlTypeWorld"] = "世界";
                d["DlSideFavorites"] = "收藏夹";
                d["DlFavoritesCount"] = "收藏夹，共 {0} 个资源";
                d["DlNoFavorites"] = "还没有收藏任何资源\n在资源详情页点「收藏」即可";
                d["DlFavAdd"] = "☆ 收藏";
                d["DlFavRemove"] = "★ 已收藏";
                d["DlFavCatNew"] = "＋ 新建分类";
                d["DlFavCatConfirm"] = "确定";
                d["DlFavCatCancel"] = "取消";
                d["DlFavOpen"] = "打开";
                d["DlFavCatTotal"] = "收藏夹，共 {0} 个分类 / {1} 个资源";
                d["DlFavInCategory"] = "收藏夹 · {0} · 共 {1} 个资源";
                d["DlFavCatEmpty"] = "该分类还没有收藏任何资源\n在资源详情页点「收藏」即可";
                d["DlFavNameEmpty"] = "分类名称不能为空";
                d["DlFavNameExists"] = "该分类已存在";
                d["DlFavCatCreated"] = "已创建分类「{0}」";
                d["DlFavCatTitle"] = "收藏到分类";
                d["DlFavSearch"] = "搜索分类或收藏的资源";
                d["DlFavSearchNoResult"] = "没有找到匹配的内容";
                d["DlFavDelete"] = "删除";
                d["DlFavCatRemoved"] = "已删除分类「{0}」";
                d["DlFavCollect"] = "收藏";
                d["DlFavCollected"] = "已收藏";
                d["DlFavCatNewLabel"] = "或输入新分类名";
                d["DlSearchPlaceholder"] = "搜索资源...";
                d["DlSearch"] = "搜索";
                d["DlSourceAny"] = "全部来源";
                d["DlSourceLoading"] = "另一来源加载中...";
                d["DlLoadingSearchAny"] = "正在从 Modrinth 与 CurseForge 加载资源...";
                d["DlLoadingSearchCf"] = "正在从 CurseForge 加载资源...";
                d["DlPartialSources"] = "部分来源暂时不可用，已显示其余结果";
                d["DlAllVersions"] = "全部版本";
                d["DlAllLoaders"] = "全部加载器";
                d["DlAllReleases"] = "全部版本";
                d["DlSelectCategory"] = "请选择左侧分类";
                d["DlDownload"] = "下载";
                d["DlLoadingVersions"] = "正在加载官方游戏版本...";
                d["DlLoadingHot"] = "正在加载热门资源...";
                d["DlLoadingSearch"] = "正在从Modrinth加载资源...";
                d["DlSearchEmpty"] = "请输入搜索关键词！";
                d["DlCancelled"] = "已取消下载";
                d["DlFailed"] = "下载失败";
                d["DlSearchFailed"] = "搜索失败";
                d["DlHotFailed"] = "加载热门资源失败";
                d["DlVersionsFailed"] = "加载版本列表失败";
                d["DlNoResults"] = "未找到相关资源";
                d["DlNoHotResources"] = "该分类暂无热门资源";
                d["DlNoGroupVersions"] = "该分组暂无版本";
                d["DlNetworkError"] = "网络错误";
                d["DlTimeout"] =
                    "网络超时：服务器在 30 秒内没有响应。\n\n" +
                    "Modrinth 在国内访问偶尔会很慢，建议先重试；仍失败的话可开启网络代理/加速器。\n\n" +
                    "原始错误：";
                d["DlConnFailed"] = "无法连接服务器，请检查网络后重试。";
                d["DlStatusAllVersions"] = "全部版本，共 {0} 个";
                d["DlStatusSeries"] = "{0}，共 {1} 个版本";
                d["DlStatusHotCount"] = "热门排行榜，共 {0} 个资源";
                d["DlStatusSearchCount"] = "搜索完成，共找到 {0} 个资源";
                d["DlTypeModpack"] = "整合包";
                d["DlTypeResourcepack"] = "资源包";
                d["DlTypeShader"] = "光影";
                d["DlTypeDatapack"] = "数据包";
                d["DlNameConflictTitle"] = "名称冲突";
                d["DlNameConflict"] = "实例名不能和原版版本号相同（{0}）。\n因为加载器需要保留原版作为基础依赖，如果同名会把原版覆盖掉。\n\n请改成别的名字，例如：{0}-{1} 或 MyWorld。";
                d["DlTipTitle"] = "提示";
                d["DlErrorTitle"] = "错误";
                d["DlDoneTitle"] = "完成";
                d["DlPartialFailed"] = "部分资源失败";
                d["DlException"] = "异常";
                d["DlMore"] = "更多";
                d["DlInstanceExists"] = "实例 {0} 已存在，是否重新下载？";
                d["DlGettingVersionInfo"] = "正在获取 {0} 的版本信息...";
                d["DlVersionInfoDone"] = "版本信息已下载";
                d["DlMissingClient"] = "缺少 client 下载信息";
                d["DlMissingAssetIndex"] = "缺少 assetIndex";
                d["DlDownloadingLibs"] = "下载库文件 ({0}/{1})";
                d["DlDownloadingAssets"] = "下载资源文件 ({0}/{1})";
                d["DlLibsClientDone"] = "库文件与客户端下载完成";
                d["DlAssetsFailed"] = "{0} 个资源失败，可能影响游戏运行。\n{1}";
                d["DlVanillaExists"] = "原版 {0} 已存在，跳过下载";
                d["DlInstallingOptifine"] = "正在下载 OptiFine...";
                d["DlDownloadingOptifine"] = "正在下载 OptiFine ...";
                d["DlInstallingLoader"] = "正在安装 {0}...";
                d["DlInstallingLoaderLong"] = "正在安装 {0}...（首次安装需下载依赖，请耐心等待）";
                d["DlOptifineNotFound"] = "未找到适配 {0} 的 OptiFine，请手动下载。";
                d["DlInstallerDownloadFailed"] = "无法下载安装器，请检查网络。";
                d["DlNoJavaForLoader"] = "未找到 Java，无法自动安装。请手动安装加载器。";
                d["DlInstallTimeout"] = "{0} 安装超时（15 分钟），已强制结束。\n可能原因：网络慢，或安装器要求下载大量依赖。";
                d["DlInstallTimeoutTitle"] = "安装超时";
                d["DlInstallErrorCode"] = "安装器返回错误代码 {0}\n{1}";
                d["DlInstallFailedTitle"] = "安装失败";
                d["DlInstallLogPath"] = "安装器完整日志：{0}";
                d["DlInstallNoOutput"] = "安装器未产生任何输出。";
                d["DlLoaderNoVersion"] = "该 Minecraft 版本没有可用的 {0} 版本。";
                d["DlInstallException"] = "安装异常";
                d["DlHandleLoaderDirFailed"] = "处理加载器目录失败";
                d["DlLoaderProcessFailed"] = "加载器处理失败";
                d["DlLoaderInstallFailed"] = "{0} 自动安装失败，请手动安装。";
                d["DlLoaderDirNotFound"] = "{0} 安装后未找到版本目录。\n已扫描：{1}\n请查看 BCL 日志了解详情。";
                d["DlNoForgeVersion"] = "无可用 Forge 版本";
                d["DlDownloadFailed"] = "下载失败";
                d["DlInstanceDone"] = "✅ {0} 下载完成";
                d["DlInstanceDoneMsg"] = "🎉 实例 {0} 下载完成！\n可在「选择版本」中找到它。";

                d["TcBack"] = "返回";
                d["TcStatusPrefix"] = "状态";
                d["TcErrorPrefix"] = "错误";
                d["TcStatusIdle"] = "状态：待机";
                d["TcStatusWaiting"] = "等待中";
                d["TcStatusHostScanning"] = "主机扫描中";
                d["TcStatusHostStarting"] = "主机启动中";
                d["TcStatusHostOk"] = "主机就绪";
                d["TcStatusGuestConnecting"] = "房客连接中";
                d["TcStatusGuestStarting"] = "房客启动中";
                d["TcStatusGuestOk"] = "房客就绪";
                d["TcStatusException"] = "发生错误";
                d["TcStatusStopped"] = "已停止";
                d["TcTipError"] = " 发生错误，请查看下方日志。";

                d["TsCreateRoom"] = "创建房间";
                d["TsCreateRoomDesc"] = "邀请朋友加入你的单人游戏。";
                d["TsJoinRoom"] = "加入房间";
                d["TsJoinRoomDesc"] = "输入你收到的邀请码，加入朋友的房间。";
                d["TsPoweredBy"] = "陶瓦联机提供支持";
                d["TsNotFound"] = "未检测到陶瓦联机核心";
                d["TsDownloadHint"] = @"下载并安装到 libs\terracotta\ 目录";
                d["TsDownload"] = "下载陶瓦联机";
                d["TsDownloading"] = "下载中...";
                d["TsGithubTip"] = " 下载慢请使用加速器加速 GitHub";
                d["TsConnecting"] = "正在连接下载服务器...";
                d["TsNotInstalled"] = "未检测到陶瓦联机核心，请先点击下载。";
                d["TsNotInstalledTitle"] = "请先下载";

                d["ThTitle"] = "创建房主房间";
                d["ThCreateRoom"] = "创建房间";
                d["ThStopRoom"] = "停止联机";
                d["ThCopy"] = "复制";
                d["ThTipDefault"] = "点击「创建房间」后，请到 Minecraft 中按 ESC → 对局域网开放你的单人世界。";
                d["ThTipWaiting"] = "点击「创建房间」后，请到 Minecraft 中按 ESC → 对局域网开放你的单人世界。";
                d["ThTipScanning"] = " 正在扫描局域网世界... 请到 Minecraft 中按 ESC → 对局域网开放你的单人世界！";
                d["ThTipStarting"] = " 已找到世界，正在建立 P2P 通道...请稍候。";
                d["ThTipReady"] = " 房间已就绪！复制邀请码发给朋友即可。";
                d["ThTipStopped"] = " 联机已停止。可再次点击「创建房间」重新开始。";
                d["ThPlayers"] = "已加入玩家";
                d["ThPlayersEmpty"] = "暂无玩家加入";
                d["ThTipCreating"] = " 正在启动陶瓦联机...请到 Minecraft 中按 ESC → 对局域网开放你的单人世界！";
                d["ThRoomCodeLabel"] = "房间邀请码";
                d["ThCopyOk"] = "已复制！";
                d["ThCopyFailed"] = "复制失败";

                d["TgTitle"] = "加入联机房间";
                d["TgInviteCode"] = "邀请码";
                d["TgJoinRoom"] = "加入房间";
                d["TgTipDefault"] = "输入房主发来的邀请码，点击「加入房间」。";
                d["TgTipWaiting"] = "输入房主发来的邀请码，点击「加入房间」。";
                d["TgTipConnecting"] = " 正在连接到房主，请稍候...";
                d["TgTipStarting"] = " 已建立连接，正在启动 Minecraft 世界...";
                d["TgTipReady"] = " 已连接到房主的房间！打开 Minecraft 即可看到局域网世界。";
                d["TgInviteCodeEmpty"] = "请输入邀请码";

                d["TcCoreNotFound"] = "陶瓦联机核心未找到，请到设置页修改「联机核心路径」";
                d["TcErrInviteCodeEmpty"] = "邀请码不能为空";
                d["TcErrProbeTimeout"] = "未能探测到 terracotta HTTP 端口（{0} 秒超时）";
                d["TcErrCannotConnectHost"] = "无法连接到主机";
                d["TcErrHostReset"] = "主机连接被重置";
                d["TcErrGuestEasytierCrash"] = "房客端 Easytier 崩溃";
                d["TcErrHostEasytierCrash"] = "房主端 Easytier 崩溃";
                d["TcErrCannotConnectMc"] = "三次均无法连接到 Minecraft";
                d["TcErrScaffoldInvalid"] = "脚手架返回无效响应";
                d["TcErrUnknown"] = "未知错误 (type={0})";

                d["ConsoleTitle"] = "BCL 日志";
                d["ConsoleAutoScroll"] = "自动滚动";
                d["ConsoleCopyAll"] = "复制全部";
                d["ConsoleExport"] = "导出日志";
                d["ConsoleClear"] = "清空";
                d["ConsoleCopiedTitle"] = "提示";
                d["ConsoleCopiedMsg"] = "日志已复制到剪贴板";
                d["ConsoleExportDialogTitle"] = "导出日志";
                d["ConsoleExportFilter"] = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*";
                d["ConsoleExportOkTitle"] = "导出成功";
                d["ConsoleExportOkMsg"] = "日志已导出到：\n{0}";
                d["ConsoleExportFailTitle"] = "错误";
                d["ConsoleExportFailMsg"] = "导出失败：{0}";

                d["MpNavHelp"] = "帮助";
                d["MpNavAbout"] = "关于与鸣谢";
                d["MpNavFeedback"] = "反馈";
                d["MpNavUpdate"] = "更新";
                d["MpNavConsole"] = "日志";

                d["MpHNoResult"] = "没有找到相关内容";
                d["MpHGuide"] = "指南";
                d["MpHMcTutorialTitle"] = "Minecraft 教程";
                d["MpHMcTutorialDesc"] = "由社区编写的 Minecraft 教程";
                d["MpHMcSection"] = "Minecraft";
                d["MpHMcOfficialTitle"] = "Minecraft 官网";
                d["MpHMcOfficialDesc"] = "Minecraft 官方站点";
                d["MpHMcCnTitle"] = "Minecraft 中文官网";
                d["MpHMcCnDesc"] = "Minecraft 中国版官方网站";
                d["MpHWikiSection"] = "百科";
                d["MpHWikiDesc"] = "Minecraft 中文百科";
                d["MpHLauncherSection"] = "启动器";

                d["MpHLauncherSelectVersion"] = "选择游戏版本";
                d["MpHLauncherSelectVersionBody1"] = "在「设置」页面选择你要启动的游戏版本。";
                d["MpHLauncherSelectVersionBody2"] = "如果列表为空，请先去「下载」页面下载一个版本。";

                d["MpHLauncherJava"] = "配置 Java";
                d["MpHLauncherJavaBody1"] = "启动器会扫描系统中已安装的 Java，启动时按版本自动匹配。";
                d["MpHLauncherJavaBody2"] = "也可以切到「手动选择」指定一个 Java 路径，适合便携版或绿色版 Java。";

                d["MpHLauncherMemory"] = "内存分配";
                d["MpHLauncherMemoryBody1"] = "启动器默认分配 1 GB ~ 4 GB 内存，足够日常游玩。";
                d["MpHLauncherMemoryBody2"] = "如果加了大量 Mod，建议在启动参数里自行调大。";

                d["MpHLauncherFail"] = "启动失败怎么办";
                d["MpHLauncherFailBody1"] = "先在「更多 → 日志」查看详细错误信息。";
                d["MpHLauncherFailBody2"] = "常见原因：Java 版本不匹配、核心文件缺失、显卡驱动过旧。";
                d["MpHLauncherFailBody3"] = "也可以在「更多 → 反馈」把日志发给作者。";
                d["MpHFeatAccount"] = "账户管理";
                d["MpHFeatAccountBody"] = "点击右上角头像打开账户菜单：点击条目切换当前账户（悬停可查看邮箱），支持新建（离线 / 微软 / 统一通行证 / 外置登录）、删除账户、导入与导出 .lg 文件。导出文件经本机 DPAPI 加密，仅当前 Windows 用户可导入。";
                d["MpHFeatMicrosoft"] = "微软正版登录";
                d["MpHFeatMicrosoftBody"] = "需自有 Azure 应用获 Mojang 授权后可用：按官方入口提交 AppID 审批（每周审核一次），通过后把 client_id 写入启动目录 bcl_config.json 的 MsaClientId 字段即可启用，无需改代码。审批期间可先用统一通行证或外置登录。";
                d["MpHFeatMsLink"] = "打开官方审批入口";
                d["MpHFeatDownload"] = "下载与安装";
                d["MpHFeatDownloadBody"] = "支持原版与 Fabric、Quilt、Forge、NeoForge、OptiFine 一键安装，BMCLAPI 镜像加速。安装失败的弹窗会显示安装器日志尾部与完整日志路径，可据此排查网络或依赖问题。";
                d["MpHFeatTerracotta"] = "陶瓦联机";
                d["MpHFeatTerracottaBody"] = "联机页创建房间后把邀请码发给朋友，房客输入邀请码加入；启动与加入会自动带上当前账户名。游戏内需按 ESC → 对局域网开放世界，已加入玩家实时显示在房间卡片中。";
                d["MpHFeatPersonalize"] = "个性化";
                d["MpHFeatPersonalizeBody"] = "支持背景图 / 视频与面板毛玻璃、桌面悬浮球、背景音乐、字体选择（系统默认或导入字体，全局实时切换）。";
                d["MpHFeatGameSet"] = "游戏设置";
                d["MpHFeatGameSetBody"] = "窗口尺寸五档：默认 / 最大化 / 全屏 / 自定义 / 与启动器一致；可自定义窗口标题栏与右下角标识，设置启动器启动后行为与进程优先级；游戏语言自动跟随启动器语言（英文→en_us、中文→zh_cn）。";
                d["MpHFeatMisc"] = "终端与更新";
                d["MpHFeatMiscBody"] = "「终端」页实时查看启动器与游戏日志并可一键导出；「更新」页检查新版本，更新策略（提醒 / 自动）在设置 → 其他中切换。";

                d["MpHPersonalizeSection"] = "个性化";
                d["MpHPersonalizeAccount"] = "账户与头像";
                d["MpHPersonalizeAccountBody1"] = "正版账户头像会自动从 Mojang 服务器获取。";
                d["MpHPersonalizeAccountBody2"] = "离线账户使用默认 Steve/Alex 头像，外置登录账户从皮肤站获取。";

                d["MpHPersonalizeConfig"] = "配置文件位置";
                d["MpHPersonalizeConfigBody1"] = "账户数据：";
                d["MpHPersonalizeConfigBody2"] = "启动器配置：";
                d["MpHPersonalizeConfigBody3"] = "均存放在启动器所在目录，覆盖更新时不会被替换。";

                d["MpHPersonalizeMultiAccount"] = "多账户管理";
                d["MpHPersonalizeMultiAccountBody1"] = "点击右上角头像可以管理多个账户。";
                d["MpHPersonalizeMultiAccountBody2"] = "支持离线 / 微软 / 统一通行证 / 外置登录四种类型。";

                d["MpAboutTitle"] = "关于";
                d["MpAboutDeveloperDesc"] = "Basic Craft Launcher 的开发者";
                d["MpThanksTitle"] = "特别鸣谢";
                d["MpThanksAwaEricDesc"] = "提供了陶瓦联机文档";
                d["MpThanksModrinthDesc"] = "提供了下载资源";
                d["MpThanksFontAwesomeDesc"] = "提供了图标";
                d["MpThanksCurseForgeDesc"] = "提供了下载资源";
                d["MpThanksCodeDesc"] = "参与代码编辑";
                d["MpThanksTerracottaName"] = "陶瓦联机";
                d["MpThanksTerracottaDesc"] = "提供了联机功能";
                d["MpThanksStarLightDesc"] = "提供了 NuGet 包启动器核心";
                d["MpViewDoc"] = "查看文档";
                d["MpOpenLink"] = "打开链接";

                d["MpFeedbackContact"] = "联系方式";
                d["MpFeedbackIntro"] = "遇到问题或有建议？欢迎通过以下方式联系作者。反馈时请附上：启动器版本、操作系统、复现步骤、日志文件（logs 目录）。";
                d["MpFeedbackEmail"] = "邮箱反馈";
                d["MpFeedbackSendEmail"] = "发送邮件";
                d["MpFeedbackGithubDesc"] = "提交问题或建议";
                d["MpFeedbackQQ"] = "QQ 群";
                d["MpFeedbackQQDesc"] = "加群交流，群号：1124847329";
                d["MpFeedbackCopyQQ"] = "复制群号";
                d["MpFeedbackQQCopied"] = "群号已复制到剪贴板";

                d["MpUpdateCurrent"] = "当前版本";
                d["MpUpdateCheck"] = "检查更新";
                d["MpUpdateChecking"] = "正在检查...";
                d["MpUpdateModeTitle"] = "更新方式";
                d["MpUpdateModeAuto"] = "自动更新（保持最新）";
                d["MpUpdateModeAutoDesc"] = "发现新版本时后台静默下载并安装，全程不弹提示，更新完成后下次打开会告知。";
                d["MpUpdateModeNotify"] = "发现新版本时提醒我";
                d["MpUpdateModeNotifyDesc"] = "启动后检查一次，发现新版本时弹窗询问是否现在更新，不会自动安装。";
                d["MpUpdateConnecting"] = "正在检查更新...";
                d["MpUpdateNoZip"] = "\n\n（未找到 zip 更新包，只能手动下载）";
                d["MpUpdateFound"] = "发现新版本：{0}\n当前版本：v{1}{2}";
                d["MpUpdateLatest"] = "当前已是最新版本（v{0}）";
                d["MpUpdateFailed"] = "检查失败：{0}\n\n（请开启加速器）";
                d["MpUpdateNow"] = "立即更新";
                d["MpUpdateManual"] = "手动下载";
                d["MpUpdateNoAutoPkg"] = "未找到自动更新包，请手动下载。";
                d["MpUpdateConfirmTitle"] = "自动更新";
                d["MpUpdateConfirmBody"] = "即将开始自动更新。\n\n更新过程：\n1. 下载更新包\n2. 自动关闭启动器\n3. 覆盖文件并重启\n\n更新期间请不要关闭电脑或断电。\n\n确定继续？";

                d["MpConsoleAutoOpen"] = "启动时自动打开";
                d["MpConsoleNewWindow"] = "新窗口打开";
                d["MpOpenConsoleFail"] = "无法打开日志窗口：{0}";

                d["UpDownloading"] = "正在下载更新包...";
                d["UpExtracting"] = "正在解压...";
                d["UpPreparingScript"] = "正在准备更新脚本...";
                d["UpLaunching"] = "正在启动更新程序...";
                d["UpClosing"] = "正在关闭启动器...";

                d["AccountMgrTitle"] = "账户管理";
                d["AccNewAccount"] = "新建账户";
                d["AccMenuDelete"] = "删除账户";
                d["AccMenuDeleteCurrent"] = "删除当前账户（{0}）";
                d["AccMenuDeleteOthers"] = "删除其他账户";
                d["AccDeleteConfirm"] = "确定删除账户 {0} 吗？\n删除后无法恢复。";
                d["AccMenuImport"] = "导入账户";
                d["AccMenuExport"] = "导出账户";
                d["AccImportEmpty"] = "账户文件为空或无法解析。";
                d["AccImportNone"] = "没有新账户：文件中的账户都已存在。";
                d["AccExportEmpty"] = "没有可导出的账户。";
                d["AccountMgrCreate"] = "创建";
                d["AccountMgrDelete"] = "删除";
                d["AccountMgrSelect"] = "选择";
                d["AccountMgrExport"] = "导出";
                d["AccountMgrImport"] = "导入";
                d["AccountMgrExportDialogTitle"] = "导出账户配置";
                d["AccountMgrImportDialogTitle"] = "导入账户配置";
                d["AccountMgrFileFilter"] = "启动器账户文件 (*.lg)|*.lg";
                d["AccountMgrExportOk"] = "导出成功！";
                d["AccountMgrExportFail"] = "导出失败：{0}";
                d["AccountMgrImportOk"] = "导入成功！";
                d["AccountMgrImportFail"] = "导入失败：{0}";
                d["AccountMgrNoSelection"] = "请先选中一个账户。";
                d["AccountMgrMsLoginTitle"] = "微软登录";
                d["AccountMgrMsLoginMsg"] = "请访问 {0} 并输入用户码：{1}\n（已复制到剪贴板）";
                d["AccountMgrMsLoginFail"] = "微软登录失败：{0}";
                d["AccountMgrMsBlocked"] =
                    "微软登录暂不可用（非启动器故障）\n\n" +
                    "登录链路（OAuth → Xbox Live → XSTS）本身正常，卡在最后一步：" +
                    "403 Invalid app registration —— 当前 client_id 的 Azure 应用注册未获 Minecraft 登录服务授权。\n\n" +
                    "官方申请入口（技术详情中的链接即为此）：https://aka.ms/AppRegInfo\n" +
                    "按流程为自有 Azure 应用提交审批；通过后把 client_id 写入启动目录 bcl_config.json 的 " +
                    "MsaClientId 字段，无需改代码即可登录。\n\n" +
                    "审批期间可先用「统一通行证 / 外置登录」游玩。\n\n" +
                    "技术详情：{0}";
                d["AccountMgrLoginFail"] = "登录失败：{0}";

                d["AccountDialogPlayerId"] = "玩家ID";
                d["AccountDialogEmail"] = "电子邮件（选填）";
                d["AccountDialogPassword"] = "密码";
                d["AccountDialogServerId"] = "服务器ID";
                d["AccountDialogOk"] = "确定";
                d["AccountDialogCancel"] = "取消";

                d["OfflineDialogTitle"] = "创建离线账户";
                d["OfflinePlayerName"] = "玩家名";
                d["OfflineWarningText"] = "玩家名如果包含英文、数字、下划线以外的内容，可能会无法进入Minecraft 1.18以后的世界！";
                d["OfflineSkinModel"] = "皮肤模型";
                d["OfflineNameRequired"] = "玩家名不能为空";

                d["Nide8DialogTitle"] = "创建统一通行证账户";
                d["Nide8FieldsRequired"] = "玩家ID、密码、服务器ID不能为空";

                d["YggDialogTitle"] = "创建外置登录账户";
                d["YggAuthUrl"] = "验证地址";
                d["YggFieldsRequired"] = "玩家ID、密码、验证地址不能为空";

                d["SetBgVideo"] = "视频";
                d["SetVideoOptions"] = "视频选项";
                d["SetVideoPath"] = "视频路径";
                d["SetVideoSound"] = "播放视频声音";
                d["SetChooseVideoTitle"] = "选择背景视频";
                d["SetVideoFilter"] = "视频文件|*.mp4;*.wmv;*.avi;*.mov;*.m4v|所有文件|*.*";

                d["SetVideoOpacity"] = "视频不透明度";
                d["SetVideoBlur"] = "视频模糊";
                d["SetVideoVolume"] = "视频音量";

                // ★ 字体资源市场

                // ★ 登录 / 注册 / 资料
                d["LoginTitle"] = "登录资源市场";
                d["LoginTabQq"] = "QQ 登录";
                d["LoginTabEmail"] = "邮箱登录";
                d["LoginQqNumber"] = "QQ 号";
                d["LoginNicknameHint"] = "昵称（仅首次注册需要填写）";
                d["LoginEmailCode"] = "邮箱验证码";
                d["LoginSendCode"] = "发送验证码";
                d["LoginSubmit"] = "登录 / 注册";
                d["LoginQqTip"] = "所有用户都必须填写邮箱验证码。填好 QQ 号（首次登录再填昵称），点「发送验证码」后把收到的验证码填进来。";
                d["LoginEmail"] = "邮箱";
                d["LoginPassword"] = "密码";
                d["LoginBtnLogin"] = "登录";
                d["LoginNoAccount"] = "还没有账号？";
                d["LoginGoRegister"] = "立即注册";
                d["LoginErrQqInvalid"] = "请输入正确的 QQ 号。";
                d["LoginErrEmpty"] = "请输入邮箱和密码。";
                d["LoginErrEmailInvalid"] = "请输入有效的邮箱地址。";
                d["LoginCodeSent"] = "验证码已发送到 {0}，请查收（含垃圾箱）。";

                d["RegisterTitle"] = "创建账号";
                d["RegisterName"] = "昵称 *";
                d["RegisterEmail"] = "邮箱 *";
                d["RegisterEmailCode"] = "邮箱验证码 *";
                d["RegisterPassword"] = "密码 *";
                d["RegisterConfirm"] = "确认密码 *";
                d["RegisterAvatarHint"] = "头像（可选，最大 500 KB）";
                d["RegisterPickAvatar"] = "选择本地图片";
                d["RegisterNoFile"] = "未选择";
                d["RegisterBio"] = "个人简介（可选）";
                d["RegisterCancel"] = "取消";
                d["RegisterSubmit"] = "注册并登录";

                d["ProfileTitle"] = "编辑资料";
                d["ProfileEmailReadOnly"] = "邮箱（不可修改）";
                d["ProfileNewPwd"] = "新密码（留空则不修改）";
                d["ProfileSave"] = "保存";
                d["ProfileCurrentAvatar"] = "当前头像";
                d["ProfileCurrentAvatarLocal"] = "当前头像（本地图片）";

                d["WidgetMenuEditProfile"] = "编辑资料";
                d["WidgetMenuChangeName"] = "修改昵称";
                d["WidgetMenuLogout"] = "退出登录";
                d["WidgetMenuDeleteAccount"] = "注销账户";
                d["WidgetDeleteAccountTitle"] = "注销账户";
                d["WidgetDeleteAccountConfirm"] = "⚠️ 确定要注销账户吗？\n\n此操作不可恢复：\n· 账号将从服务器彻底删除\n· 昵称、头像、简介将全部清空\n· 该 QQ/邮箱可重新注册为新账号\n\n确定继续？";
                d["WidgetDeleteAccountConfirm2"] = "最后确认：真的要注销吗？";
                d["WidgetDeleteAccountDone"] = "账户已注销。";

                d["WidgetNeedLogin"] = "请先登录。";
                d["QqNameDialogPrompt"] = "输入新的昵称：";
                d["CommonOk"] = "确定";
                d["CommonCancel"] = "取消";
                d["CommonPrompt"] = "提示";
                d["CommonConfirm"] = "确定";
                d["CommonLoading"] = "加载中";
                d["CommonEmpty"] = "(空)";
                d["CommonUnknown"] = "未知";
                d["AccountTypeOffline"] = "离线账户";
                d["AccountTypeMicrosoft"] = "微软账户";
                d["AccountTypeNide8"] = "统一通行证";
                d["AccountTypeYggdrasil"] = "外置登录";
                d["DlgTitle"] = "提示";
                d["DlgOk"] = "确定";
                d["DlgCancel"] = "取消";
                d["DlgYes"] = "是";
                d["DlgNo"] = "否";
                d["VerSetFolderAdd"] = "添加 .minecraft\n文件夹";
                d["VerSetFolderTitle"] = ".minecraft 文件夹";
                d["VerSetFolderPickerTitle"] = "选择 .minecraft 文件夹";
                d["VerSetFolderNoVersions"] = "这个文件夹里还没有 versions 目录，下载或安装版本后才会出现在列表里。";
                d["VerSetFolderRemove"] = "从列表移除";
                d["VerSetFolderRemoveConfirm"] = "从侧边栏移除「{0}」吗？\n\n只从列表移除，不会删除磁盘上的文件夹。";
                d["VerSetFolderAtLeastOne"] = "侧边栏至少要保留一个游戏文件夹。";
                d["AppFatalTitle"] = "致命异常";
                d["AppUiErrorTitle"] = "程序异常";
                d["AppUiErrorBody"] = "UI线程未处理异常：{0}\n\n{1}";
                d["AppFatalBody"] = "全局严重异常：{0}\n\n{1}";
                d["AppImportEmpty"] = "导入失败：文件内容为空";
                d["AppUpdatedTitle"] = "更新完成";
                d["AppUpdatedBody"] = "Basic Craft Launcher 已更新到 {0}";
                d["AppUpdatedFrom"] = "\n\n更新自 {0}";
                d["AppImportOkTitle"] = "导入成功";
                d["AppImportOkBody"] = "成功导入 {0} 个账户！";
                d["AppImportFailBody"] = "导入失败：{0}";
                d["AppLgFileDesc"] = "BCL 启动器账户配置文件";

                // ★ 版本设置
                d["HomeVersionSettings"] = "版本设置";
                d["HomeWaitGameWindow"] = "请等待游戏窗口运行...";
                d["DdGameLabel"] = "原版游戏";
                d["DdDescNone"] = "作者没有留下简介。";
                d["DdLoadingInfo"] = "正在加载资源信息...";
                d["DdLoaders"] = "支持的加载器：";
                d["DdLoadersNone"] = "（暂无适配）";
                d["DdGameVersionLabel"] = "游戏版本";
                d["DdModVersionLabel"] = "模组版本";
                d["DdLoaderLabel"] = "加载器";
                d["DdInstanceLabel"] = "实例名称";
                d["DdDownload"] = "下载";
                d["DdDownloading"] = "正在下载...";
                d["DdDownloadDone"] = "✅ 下载完成";
                d["DdDownloadFail"] = "下载失败";
                d["DdNoModVersion"] = "该版本没有可下载的模组版本";
                d["DdNameEmpty"] = "实例名称不能为空。";
                d["DmTitle"] = "下载管理";
                d["DmEmpty"] = "暂无下载任务";
                d["DmClearFinished"] = "清除已完成";
                d["DmRemove"] = "移除";
                d["DmWaiting"] = "排队中";
                d["DlFloatTitle"] = "下载中";
                d["DlFloatCount"] = "{0} 个任务";
                d["DmDone"] = "已完成";
                d["DmFailed"] = "失败";
                d["DmGameDownload"] = "游戏下载";
                d["DmUpdaterTitle"] = "启动器更新";
                d["DdQueued"] = "已加入下载管理";

                // ★ 前置模组（依赖）
                d["DdDepTitle"] = "前置模组";
                d["DdDepIntro"] = "「{0}」需要以下前置模组，请先下载安装。";
                d["DdDepRequired"] = "必需";
                d["DdDepOptional"] = "可选";
                d["DdDepNone"] = "没有前置模组";
                d["DdDepSkip"] = "仍然只下当前模组";
                d["DdDepClose"] = "关闭";
                d["VerSetTitle"] = "版本设置";
                d["VerSetBack"] = "返回";
                d["VerSetNavGame"] = "游戏";
                d["VerSetNavSettings"] = "设置";
                d["VerSetNavMods"] = "模组";
                d["VerSetNavSaves"] = "存档";
                d["VerSetOpenFolder"] = "版本文件夹";
                d["VerSetNoVersion"] = "还没有选择游戏版本，请先点「选择版本」选一个。";
                d["VerSetVanilla"] = "原版 / 未知加载器";
                d["VerSetPersonalize"] = "个性化";
                d["VerSetVersionName"] = "版本名字";
                d["VerSetVersionDesc"] = "版本描述";
                d["VerSetShortcuts"] = "快捷方式";
                d["VerSetVersionFolder"] = "版本文件夹";
                d["VerSetSavesFolder"] = "存档文件夹";
                d["VerSetModsFolder"] = "Mod 文件夹";
                d["VerSetAdvanced"] = "高级管理";
                d["VerSetExportScript"] = "导出启动脚本";
                d["VerSetExportScriptFilter"] = "批处理文件 (*.bat)|*.bat|所有文件 (*.*)|*.*";
                d["VerSetRepairFiles"] = "补全文件";
                d["VerSetDeleteVersion"] = "删除版本";
                d["VerSetFolderMissing"] = "文件夹不存在：";
                d["VerSetExportDone"] = "已导出到：";
                d["VerSetRepairing"] = "正在补全核心文件...";
                d["VerSetRepairDone"] = "核心文件检查完成。";
                d["VerSetDeleteCurrent"] = "这是当前正在使用的版本，不能删除。请先切换到别的版本。";
                d["VerSetDeleteConfirm"] = "确定要删除版本「{0}」吗？\n\n此操作会删除整个版本文件夹，不可恢复。";
                d["VerSetDeleteConfirmCurrent"] = "确定要删除版本「{0}」吗？\n\n这是当前选择的版本，删除后会自动切换到其他版本。\n此操作会删除整个版本文件夹，不可恢复。";
                d["VerSetDeleteDone"] = "版本已删除。";
                d["VerSetSettingsTip"] = "这里的选项与「设置 → 游戏」共用，改完立即生效。";
                d["VerSetRefresh"] = "刷新";
                d["VerSetOpen"] = "打开";
                d["VerSetModSearchHint"] = "搜索模组...";
                d["VerSetModCount"] = "共 {0} 个模组";
                d["VerSetModScanning"] = "正在扫描模组...";
                d["VerSetModIcons"] = "正在获取模组图标...";
                d["VerSetModEmpty"] = "这个版本的 mods 文件夹里还没有模组";
                d["VerSetModNoMatch"] = "没有匹配的模组";
                d["VerSetModOpenFolder"] = "打开所在文件夹";
                d["VerSetModDelete"] = "删除";
                d["VerSetModDeleteConfirm"] = "确定删除「{0}」吗？";
                d["VerSetSaveEmpty"] = "还没有存档";
                d["VerSetSaveModified"] = "最后修改：{0}";
                d["SetMemory"] = "内存";
                d["SetMaxMemory"] = "最大内存";
                d["SetGameWindowSize"] = "游戏窗口尺寸";
                d["VerSetNavResourcePacks"] = "资源包";
                d["VerSetNavShaderPacks"] = "光影";
                d["VerSetResourcePacksFolder"] = "资源包文件夹";
                d["VerSetShaderPacksFolder"] = "光影文件夹";
                d["VerSetPackEmpty"] = "这里还没有东西";
                d["VerSetPackFolder"] = "文件夹";
            }

            return d;
        }
    }
}
