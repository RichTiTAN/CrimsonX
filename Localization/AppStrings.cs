/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using Avalonia.Controls;

namespace CrimsonX.Localization
{
    public static class AppStrings
    {
        // ── Language Helpers ──

        public static bool IsPersian { get; private set; } = false;

        public static string AppName => "CrimsonX";

        public static void SetLanguage(string lang)
        {
            IsPersian = lang == "PERSIAN";
        }

        public static void Apply(TextBlock? tb, string text, bool forceLtr = false, string? latinFont = null)
        {
            if (tb == null) return;
            tb.Text = text;
            if (IsPersian)
            {
                tb.FontFamily = new global::Avalonia.Media.FontFamily("Segoe UI");
                tb.FlowDirection = forceLtr
                    ? global::Avalonia.Media.FlowDirection.LeftToRight
                    : global::Avalonia.Media.FlowDirection.RightToLeft;
            }
            else
            {
                tb.FontFamily = string.IsNullOrWhiteSpace(latinFont)
                    ? global::Avalonia.Media.FontFamily.Default
                    : new global::Avalonia.Media.FontFamily(latinFont);
                tb.FlowDirection = global::Avalonia.Media.FlowDirection.LeftToRight;
            }
            var alignment = AlignmentFor(tb.HorizontalAlignment, forceLtr, IsPersian);
            if (alignment != tb.HorizontalAlignment &&
                alignment != global::Avalonia.Layout.HorizontalAlignment.Stretch)
            {
                tb.HorizontalAlignment = alignment;
            }
        }

        public static global::Avalonia.Layout.HorizontalAlignment AlignmentFor(
            global::Avalonia.Layout.HorizontalAlignment current, bool forceLtr, bool persian)
            => forceLtr && persian && current != global::Avalonia.Layout.HorizontalAlignment.Center
                ? global::Avalonia.Layout.HorizontalAlignment.Left
                : current;

        public static void ApplyBtn(Button? btn, string text)
        {
            if (btn == null) return;
            btn.Content = text;
            if (IsPersian)
            {
                btn.FontFamily = new global::Avalonia.Media.FontFamily("Segoe UI");
            }
            else
            {
                btn.FontFamily = global::Avalonia.Media.FontFamily.Default;
            }
            btn.FlowDirection = global::Avalonia.Media.FlowDirection.LeftToRight;
        }

        public static void ApplyToolTip(Control? c, string text)
        {
            if (c == null) return;
            if (IsPersian)
            {
                var tb = ToolTipText(text);
                ToolTip.SetTip(c, tb);
            }
            else
            {
                ToolTip.SetTip(c, text);
            }
        }

        public static global::Avalonia.Controls.TextBlock ToolTipText(string text)
        {
            var tb = new global::Avalonia.Controls.TextBlock { Text = text };
            StyleToolTipText(tb);
            return tb;
        }

        public static void StyleToolTipText(global::Avalonia.Controls.TextBlock tb)
        {
            if (IsPersian)
            {
                tb.FlowDirection = global::Avalonia.Media.FlowDirection.RightToLeft;
                tb.FontFamily    = new global::Avalonia.Media.FontFamily("Segoe UI");
                tb.TextWrapping  = global::Avalonia.Media.TextWrapping.Wrap;
                tb.MaxWidth      = 300;
            }
            else
            {
                tb.ClearValue(global::Avalonia.Controls.TextBlock.FlowDirectionProperty);
                tb.ClearValue(global::Avalonia.Controls.TextBlock.FontFamilyProperty);
                tb.ClearValue(global::Avalonia.Controls.TextBlock.TextWrappingProperty);
                tb.ClearValue(global::Avalonia.Controls.TextBlock.MaxWidthProperty);
            }
        }

        // ── Navigation ──

        public static string NavHome            => IsPersian ? "خانه" : "HOME";

        public static string NavSplitTunneling  => IsPersian ? "اسپلیت تانل" : "SPLIT TUNNELING";

        public static string NavSettings        => IsPersian ? "تنظیمات" : "SETTINGS";

        public static string NavAbout           => IsPersian ? "درباره ما" : "ABOUT";

        public static string NavAppsGames       => IsPersian ? "برنامه ها و بازی ها" : "APPS & GAMES";
        public static string NavProfiles        => IsPersian ? "پروفایل ها" : "PROFILES";

        public static string ProfilesAddEdit    => IsPersian ? "افزودن/ویرایش" : "ADD/EDIT";

        // ── Home (Connect & Quick Settings) ──

        public static string ConnectedTo        => IsPersian ? "به"                 : "TO";

        public static string ProxyMode          => IsPersian ? "حالت پروکسی"       : "PROXY MODE";

        public static string VpnMode            => IsPersian ? "حالت VPN"          : "VPN MODE";

        public static string ClearProxy         => IsPersian ? "بدون پروکسی"       : "CLEAR PROXY";

        public static string LbPolicy           => IsPersian ? "سیاست تعادل بار"   : "LOAD-BALANCE";

        public static string QuickSettings      => IsPersian ? "تنظیمات سریع" : "QUICK SETTINGS";

        public static string Customize          => IsPersian ? "شخصی سازی" : "CUSTOMIZE";

        public static string StatusConnecting => IsPersian ? "در حال اتصال..." : "CONNECTING";

        public static string StatusConnected => IsPersian ? "متصل" : "CONNECTED";

        public static string StatusConnectedWord => IsPersian ? "متصل" : "Connected";

        public static string StatusDisconnect => IsPersian ? "قطع اتصال" : "DISCONNECT";

        public static string StatusStopEngine => IsPersian ? "توقف موتور" : "STOP ENGINE";

        public static string StatusNotConnected => IsPersian ? "متصل نیست" : "NOT CONNECTED";

        public static string StatusConnect => IsPersian ? "اتصال" : "CONNECT";

        public static string ApplyChanges => IsPersian ? "اعمال" : "APPLY";

        public static string ToastRulesApplied => IsPersian ? "قوانین برنامه اعمال شد." : "App rules applied.";

        public static string ToastRulesApplyFailed => IsPersian ? "اعمال قوانین برنامه ناموفق بود؛ لطفاً دوباره متصل شوید." : "Failed to apply app rules.";

        public static string NoInternetTitle => IsPersian ? "عدم اتصال به اینترنت" : "No Internet Connection";

        public static string NoInternetMessage => IsPersian ? "به نظر می رسد اتصال اینترنت شما کار نمی کند. مطمئن هستید می خواهید متصل شوید؟" : "You don't seem to have a working internet connection. Are you sure you want to connect?";

        public static string StatusDisconnected => IsPersian ? "منتظر اتصال" : "Disconnected";

        // ── GitHub star prompt ──

        public static string StarPrompt => IsPersian
            ? "از برنامه راضی هستید؟ در GitHub به ما ستاره بدهید"
            : "Like the app? Give us a star on GitHub";

        public static string StarPromptTip => IsPersian
            ? "مخزن CrimsonX را در GitHub باز کنید"
            : "Open the CrimsonX repository on GitHub";

        public static string StarPromptHideTip => IsPersian
            ? "هرگز نشان نده"
            : "Never show this again";

        public static string StarPromptCloseTip => IsPersian
            ? "بستن"
            : "Dismiss";

        // ── Overlay live status cluster ──

        public static string OverlayStatsActive       => IsPersian ? "فعال" : "ACTIVE";

        public static string OverlayStatsProxyMode    => ProxyMode;

        // ── Overlay hover boxes 

        public static string OverlayStatsNoConnections => IsPersian ? "بدون اتصال فعال" : "No active connections";

        public static string OverlayStatsNoTraffic     => IsPersian ? "بدون ترافیک" : "No traffic";

        public static string OverlayStatsMoreApps      => IsPersian ? "… و {0} برنامه دیگر" : "…and {0} more";

        // ── Stats & Logs ──

        public static string OpenLocalPort      => IsPersian ? "پورت لوکال"       : "LOCAL PORT";

        public static string OpenLanPort        => IsPersian ? "پورت لن"         : "LAN PORT";

        public static string LanPortDisabled    => IsPersian ? "غیرفعال"          : "Disabled";

        public static string SessionLabel       => IsPersian ? "نشست"             : "SESSION";

        public static string StatusLabel        => IsPersian ? "وضعیت"            : "STATUS";

        public static string StatusOffline      => IsPersian ? "آفلاین"            : "Offline";

        public static string LocationLabel      => IsPersian ? "موقعیت"           : "LOCATION";

        public static string PublicIpLabel      => IsPersian ? "آی پی"            : "IP ADDRESS";

        public static string PingLabel          => IsPersian ? "پینگ"             : "PING";

        public static string TcpPingPrefix      => IsPersian ? "پینگ TCP: "         : "TCP PING: ";

        public static string PingSlowSuffix     => IsPersian ? " (کند)"             : " (slow)";

        public static string TotalLabel         => IsPersian ? "مجموع"            : "TOTAL";

        public static string DownloadLabel      => IsPersian ? "دانلود"           : "DOWNLOAD";

        public static string UploadLabel        => IsPersian ? "آپلود"            : "UPLOAD";

        public static string GeoTracing             => IsPersian ? "در حال جستجو..." : "Tracing...";

        public static string GeoTimeout             => IsPersian ? "ناموفق"          : "Timeout";

        public static string GeoUnknown             => IsPersian ? "نامشخص"          : "Unknown";

        public static string ToastPingFailed        => IsPersian ? "پینگ ناموفق بود" : "Ping failed";

        public static string ToastPingTimedOut      => IsPersian ? "زمان پینگ تمام شد" : "Ping timed out";

        // ── Split Tunneling ──

        public static string SplitTunnelDirectUDP => IsPersian ? "UDP مستقیم" : "DIRECT UDP";

        public static string Disabled           => IsPersian ? "غیرفعال"           : "DISABLED";

        public static string Exclusive          => IsPersian ? "اختصاصی"           : "EXCLUSIVE";

        public static string Inclusive          => IsPersian ? "شامل"              : "INCLUSIVE";

        public static string DomainsAndIps      => IsPersian ? "دامنه ها، IPها و پورت ها" : "DOMAINS, IPs & PORTS";

        public static string Applications       => IsPersian ? "برنامه ها"          : "APPLICATIONS";

        public static string BlockedDomains     => IsPersian ? "دامنه ها، IPها و پورت های مسدود شده" : "BLOCKED DOMAINS, IPs & PORTS";

        public static string SplitExplanationExclusive => IsPersian ? "فقط برنامه ها، دامنه ها، آیپی ها و پورت های لیست شده در اینجا از پروکسی مستثنی می شوند." : "Only bypass the proxy for the apps, domains, IPs and ports listed below.";

        public static string SplitExplanationInclusive => IsPersian ? "فقط برنامه ها، دامنه ها، آیپی ها و پورت های لیست شده در اینجا از طریق پروکسی هدایت می شوند." : "Only route the apps, domains, IPs and ports listed below through the proxy.";

        public static string LocationsTitle => IsPersian ? "مکان ها" : "LOCATIONS";

        public static string ExcludeContinentAsia => RegionAsia;

        public static string ExcludeContinentEurope => RegionEurope;

        public static string ExcludeContinentNorthAmerica => RegionNorthAmerica;

        public static string ExcludeContinentSouthAmerica => RegionSouthAmerica;

        public static string ExcludeContinentAfrica => RegionAfrica;

        public static string ExcludeContinentOceania => RegionOceania;

        // ── Apps & Games Overlay ──

        public static string ToggleOn => IsPersian ? "روشن" : "ON";

        public static string ToggleOff => IsPersian ? "خاموش" : "OFF";

        public static string MasterRulesEnabled => ToggleOn;

        public static string MasterRulesDisabled => ToggleOff;

        public static string AdvancedRulesVpnOnlyTitle => IsPersian ? "نیاز به حالت VPN" : "VPN MODE REQUIRED";

        public static string AdvancedRulesVpnOnlyMsg => IsPersian ? "قوانین پیشرفته فقط در حالت VPN قابل فعال سازی هستند. آیا مایل به تغییر به حالت VPN و ادامه هستید؟" : "ADVANCED RULES CAN ONLY BE ENABLED IN VPN MODE, DO YOU WISH TO SWITCH TO VPN MODE AND CONTINUE?";

        public static string FilterAll => RegionAll;

        public static string LocationsRegions => IsPersian ? "مناطق" : "REGIONS";

        public static string LocationsCountries => IsPersian ? "کشورها" : "COUNTRIES";

        public static string ExitNodeDefault => IsPersian ? "پیش فرض" : "DEFAULT";

        public static string ExitNodeCustom => IsPersian ? "سفارشی" : "CUSTOM";

        public static string ExitNodeCustomRow => IsPersian ? "سفارشی" : "Custom";

        public static string ExitNodeAutoRow => IsPersian ? "خودکار" : "Auto";

        public static string ExitNodeFetching => IsPersian ? "در حال دریافت..." : "FETCHING...";

        public static string ExitNodeSourceUnavailable => IsPersian ? "منبع در دسترس نیست" : "SOURCE UNAVAILABLE";

        public static string ExitNodeNoCountries => IsPersian ? "کشوری یافت نشد" : "NO COUNTRIES";

        public static string ProtonExitTitle => IsPersian ? "خروجی پروتون" : "PROTON EXIT";

        public static string ProtonRefreshGuestButton => IsPersian ? "تازه سازی پروفایل مهمان" : "REFRESH GUEST PROFILE";

        public static string ProtonStatusIdle => IsPersian
            ? "در فهرست خروج، خودکار یا یک کشور را انتخاب کنید. نشست مهمان هنگام اتصال ساخته می شود."
            : "Pick AUTO or a country in the exit list. The guest session is created on connect.";

        public static string TtProtonRefreshGuest => IsPersian
            ? "همین حالا از پروتون یک نشست مهمان تازه بگیرید. نتیجه موفق یا ناموفق اعلام می شود."
            : "Ask Proton for a fresh guest session now. You are told whether it worked.";

        public static string ProtonGuestRefreshing => IsPersian
            ? "در حال گرفتن نشست مهمان تازه..."
            : "Requesting a fresh guest session...";

        public static string ProtonGuestRefreshed => IsPersian
            ? "پروفایل مهمان تازه شد."
            : "Guest profile refreshed.";

        public static string ProtonGuestRefreshFailed(string reason) => IsPersian
            ? $"تازه سازی پروفایل مهمان ناموفق بود — {reason}. پس از اتصال به برنامه دوباره تلاش کنید."
            : $"Guest profile refresh failed — {reason}. Try again after connecting to the app.";

        public static string ProtonLocationsLabel => IsPersian ? "مکان ها" : "LOCATIONS";

        public static string ProtonFetchButton => IsPersian ? "دریافت مکان ها" : "FETCH LOCATIONS";

        public static string TtProtonFetch => IsPersian
            ? "فهرست مکان های سرورهای رایگان پروتون را همین حالا دریافت کنید."
            : "Fetch the free Proton server locations now.";

        public static string ProtonFetching => IsPersian ? "در حال دریافت مکان های پروتون..." : "FETCHING PROTON LOCATIONS...";

        public static string ProtonLocationsUnavailable => IsPersian
            ? "مکان های پروتون در دسترس نیستند. برای تلاش دوباره دریافت را بزنید."
            : "Proton locations are unavailable. Tap FETCH to retry.";

        public static string ProtonErrorTimeout => IsPersian
            ? "پروتون به موقع پاسخ نداد"
            : "Proton did not answer in time";

        public static string ProtonErrorUnreachable => IsPersian
            ? "ارتباط با پروتون برقرار نشد"
            : "Proton could not be reached";

        public static string ProtonErrorUnreachableDetail(string detail) => IsPersian
            ? $"ارتباط با پروتون برقرار نشد ({detail})"
            : $"Proton could not be reached ({detail})";

        public static string ProtonErrorRefusedSession => IsPersian
            ? "پروتون نشست مهمان را رد کرد (8004)"
            : "Proton refused the guest session (8004)";

        public static string ProtonErrorVerification => IsPersian
            ? "پروتون درخواست تأیید انسانی کرد"
            : "Proton asked for human verification";

        public static string ProtonErrorRateLimited => IsPersian
            ? "پروتون درخواست را محدود کرد؛ کمی بعد دوباره امتحان کنید"
            : "Proton rate-limited the request; try again shortly";

        public static string ProtonErrorCredentiallessDisabled => IsPersian
            ? "نشست مهمان پروتون غیرفعال است"
            : "Proton has disabled guest sessions";

        public static string ProtonErrorRejected(int code) => IsPersian
            ? $"پروتون درخواست را رد کرد (کد {code})"
            : $"Proton rejected the request (code {code})";

        public static string ProtonFetchFailed(string reason) => IsPersian
            ? $"دریافت ناموفق — {reason} · پس از اتصال به برنامه دوباره تلاش کنید"
            : $"FETCH FAILED — {reason} · try again after connecting to the app";

        public static string ToastProtonLocationsUpdated(int count) => IsPersian
            ? $"مکان های پروتون به روز شد — {count} مکان رایگان"
            : $"Proton locations updated — {count} free locations";

        public static string ToastProtonLocationsFailed(string reason) => IsPersian
            ? $"دریافت مکان های پروتون ناموفق بود — {reason}. پس از اتصال به برنامه دوباره تلاش کنید."
            : $"Proton locations could not be fetched — {reason}. Try again after connecting to the app.";

        public static string ToastProtonVerificationAccepted => IsPersian
            ? "تأیید انسانی پذیرفته شد."
            : "Human verification accepted.";

        public static string ToastProtonVerificationRejected => IsPersian
            ? "تأیید انسانی هنوز پذیرفته نشد — بررسی را در مرورگر تمام کنید و دوباره VERIFY را بزنید."
            : "Human verification was not accepted yet — finish the check in the browser, then press VERIFY again.";

        public static string ToastProtonVerificationFailed => IsPersian
            ? "تأیید انسانی کامل نشد."
            : "Human verification could not be completed.";

        public static string ProtonLocationsLoaded(int count) => IsPersian
            ? $"نشست مهمان · WireGuard · {count} مکان رایگان"
            : $"Guest session · WireGuard · {count} free locations";

        public static string ProtonFetchRow => IsPersian ? "دریافت مکان های پروتون" : "FETCH PROTON LOCATIONS";

        public static string TtProtonExit => IsPersian
            ? "مکان های پروتون از سرورهای رایگان پروتون با یک نشست مهمان ناشناس استفاده می کنند؛ نیازی به حساب نیست."
            : "Proton locations use Proton's free servers through an anonymous guest session - no account needed.";

        public static string TtProtonExitSettings => IsPersian
            ? "خروجی پروتون با یک پروفایل مهمان ناشناس کار می کند که خودکار ثبت می شود (هنگام اجرا و پس از اولین اتصال). با تازه سازی پروفایل مهمان، نشست مهمان از نو گرفته می شود و با دریافت مکان ها، فهرست کشورهای سرورهای رایگان به روز می شود. نیازی به حساب پروتون نیست."
            : "The Proton exit runs on an anonymous guest profile that is registered automatically (at launch and after the first connection). REFRESH GUEST PROFILE renews it, and FETCH LOCATIONS updates the free-server country list. No Proton account is needed.";

        public static string ProtonFetchRetryRow => IsPersian ? "تلاش دوباره برای مکان های پروتون" : "RETRY PROTON LOCATIONS";

        public static string ProtonNoFreeServer(string country) => IsPersian
            ? $"پروتون همین حالا سرور رایگانی در {country} ندارد."
            : $"Proton has no free server in {country} right now.";

        public static string ToastProtonExitNotPrepared(string reason) => IsPersian
            ? "خروجی پروتون آماده نشد؛ بدون آن وصل می شوید. " + reason
            : "The Proton exit was not prepared, so this connection runs without it. " + reason;


        public static string ExitNodeSubmit => Submit;

        public static string ExitNodeSelectHint => IsPersian ? "یک کشور انتخاب کنید" : "Pick a country";

        public static string ToastExitNodeCountryUpdated => IsPersian ? "کانفیگ نود خروجی به روز شد." : "The exit node's config was updated.";

        public static string ToastExitNodeCountryRemoved => IsPersian ? "این کشور دیگر ارائه نمی شود؛ نود خروجی خاموش شد." : "That country is no longer offered - the exit node was turned off.";

        public static string FilterGames => IsPersian ? "بازی ها" : "Games";

        public static string FilterLaunchers => IsPersian ? "لانچرها" : "Launchers";

        public static string FilterOther => Other;

        public static string ConfigBadge => IsPersian ? "کانفیگ" : "CONFIG";
        public static string CustomConfigSlotTitle(int slot) => IsPersian ? $"کانفیگ {slot:00}" : $"CONFIG {slot:00}";
        public static string BuilderNewTitle => IsPersian ? "کانفیگ جدید" : "NEW CONFIG";
        public static string BuilderEditTitle => IsPersian ? "ویرایش کانفیگ" : "EDIT CONFIG";
        public static string BuilderNewTooltip => IsPersian ? "ساخت کانفیگ جدید" : "Write a new config";
        public static string BuilderEditTooltip => IsPersian ? "ویرایش این کانفیگ" : "Edit this config";
        public static string BuilderUnreadable => IsPersian ? "این کانفیگ در ویرایشگر باز نمی شود." : "This config cannot be opened in the editor.";
        public static string BuilderProtocolLabel => IsPersian ? "پروتکل" : "PROTOCOL";
        public static string RawEditorTitle => IsPersian ? "ویرایش متن کانفیگ" : "EDIT CONFIG TEXT";
        public static string RawEditorHint => IsPersian ? "این کانفیگ در ویرایشگر فرم باز نمی شود؛ متن را مستقیم ویرایش و ذخیره کنید." : "This config can't be opened in the form editor - edit the text directly and save.";
        public static string RawEditorEmpty => IsPersian ? "متنی برای ذخیره وجود ندارد." : "There is no config text to save.";
        public static string TtSavedConfigEdit => IsPersian ? "ویرایش این کانفیگ" : "Edit this config";
        public static string TtCustomConfigSlotEnable => IsPersian ? "این کانفیگ در اتصال بعدی استفاده شود." : "Use this config on the next connection.";

        public static string AddToggle => IsPersian ? "افزودن +" : "ADD +";

        public static string AddProgram => IsPersian ? "افزودن برنامه" : "ADD PROGRAM";

        public static string Update => IsPersian ? "به روزرسانی" : "UPDATE";

        public static string TypeLabel => IsPersian ? "نوع" : "TYPE";

        public static string Game => IsPersian ? "بازی" : "Game";

        public static string Launcher => IsPersian ? "لانچر" : "Launcher";

        public static string Other => IsPersian ? "سایر" : "Other";

        public static string AppLabel => IsPersian ? "برنامه" : "APP";

        public static string RoutingLabel => IsPersian ? "مسیریابی" : "ROUTING";

        public static string RoutingProxy => IsPersian ? "پروکسی" : "Proxy";

        public static string RoutingDirect => IsPersian ? "مستقیم" : "Direct";

        public static string RoutingCustom => IsPersian ? "پروکسی دلخواه" : "Custom Proxy";

        public static string RoutingCustomShort => IsPersian ? "کانفیگ دلخواه" : "CUSTOM";

        public static string CustomProxyLabel => IsPersian ? "پروکسی دلخواه" : "CUSTOM PROXY";

        public static string HintBtn => IsPersian ? "راهنما" : "HINT";

        public static string RestoreDefaults => IsPersian ? "بازگردانی پیش فرض ها" : "RESTORE DEFAULTS";

        public static string RenameDisplayName => IsPersian ? "برای تغییر نام کلیک کنید" : "Click to rename";

        // ── Custom proxy hint dialog ──

        public static string CustomProxyHintTitle => IsPersian ? "نحوه استفاده از پروکسی دلخواه" : "How to use the custom proxy";

        public static string CustomProxyHintStep1Tag => IsPersian ? "مرحله ۰۱" : "STEP 01";

        public static string CustomProxyHintStep1 => IsPersian
            ? "یک کانفیگ xray، وایرگارد یا اپن وی پی ان (فایل ovpn. یا conf.) را در کادر متن پیست کنید، یا با زدن فلش یکی از کانفیگ های ذخیره شده را انتخاب کنید."
            : "Paste an xray config, a WireGuard or an OpenVPN config (.conf / .ovpn) in the text box, or choose one from your saved configs by pressing the arrow.";

        public static string CustomProxyHintStep2Tag => IsPersian ? "مرحله ۰۲" : "STEP 02";

        public static string CustomProxyHintStep2 => IsPersian
            ? "اگر کانفیگ هنوز ذخیره نشده است، دکمه ذخیره (SAVE) را بزنید."
            : "If the config is not saved yet, click the SAVE button.";

        public static string CustomProxyHintStep3Tag => IsPersian ? "مرحله ۰۳" : "STEP 03";

        public static string CustomProxyHintStep3 => IsPersian
            ? $"در گزینه های مسیریابی، TCP، UDP یا هر دو را روی «{RoutingCustom}» بگذارید."
            : $"In the routing options, set TCP, UDP or both to \u201C{RoutingCustom}\u201D.";

        public static string CustomProxyHintStep4Tag => IsPersian ? "مرحله ۰۴ (اختیاری)" : "STEP 04 (OPTIONAL)";

        public static string CustomProxyHintStep4 => IsPersian
            ? "اگر بیش از یک اتصال اینترنت دارید، می توانید انتخاب کنید کدام یک از پروکسی استفاده کند."
            : "If you have more than one internet connection, you can choose which one should use the proxy.";

        public static string CustomProxyPlaceholder => IsPersian ? "vless:// یا wireguard:// یا ovpn. یا JSON" : "vless:// / wireguard:// / .ovpn / sing-box JSON";

        public static string CustomProxyHint => IsPersian ? "فقط برای این برنامه استفاده می شود" : "Used only by this program";

        public static string CustomProxyTooltip => IsPersian
            ? "یک کانفیگ را وارد یا پیست کنید، یا از فلش یکی از کانفیگ های ذخیره شده را انتخاب کنید. برای استفاده، مسیریابی یکی از پروتکل ها را روی کانفیگ دلخواه بگذارید."
            : "Type or paste a config, or pick a previously saved one from the arrow. Set a protocol's routing to CUSTOM PROXY to use it.";

        public static string CustomProxyNoResponse => IsPersian ? "کانفیگ دلخواه پاسخی نداد!" : "CUSTOM CONFIG DID NOT RESPOND!";

        public static string CustomProxyNone => IsPersian ? "بدون کانفیگ" : "NONE";

        public static string CustomProxyAuto => IsPersian ? "خودکار" : "AUTO";

        public static string CustomAutoNeedsConfig => IsPersian
            ? "گزینه «خودکار» به یک کانفیگ از خودتان در کادر دیگر نیاز دارد — آن را اضافه کنید یا از اتصال معمولی استفاده کنید."
            : "AUTO needs your own config in the other box - add one, or use the normal Connect button.";

        public static string CustomProxyEmpty => IsPersian ? "کانفیگ دلخواه خالی است!" : "Custom config is empty!";

        public static string CustomProxyRequired => IsPersian ? "برای حالت کانفیگ دلخواه باید کانفیگ وارد شود!" : "Custom routing needs a config!";

        public static string ToastCustomProxySaved => IsPersian ? "کانفیگ دلخواه ذخیره شد" : "Custom config saved";

        public static string ToastCustomProxyInvalid => IsPersian ? "کانفیگ دلخواه نامعتبر است!" : "Invalid custom config!";

        public static string ToastCustomProxyRejected => IsPersian ? "کانفیگ دلخواه توسط سینگ باکس رد شد!" : "Custom config rejected by sing-box!";

        public static string ToastExitNodeRefused => IsPersian ? "این خروجی رد شد: " : "This exit node was refused: ";

        public static string ToastCustomProxyDropped => IsPersian ? "کانفیگ دلخواه نامعتبر نادیده گرفته شد" : "Invalid custom config ignored";

        public static string ToastCustomProxyPoolFull => IsPersian ? "لیست کانفیگ های ذخیره شده پر است" : "Saved configs list is full";

        public static string ToastCustomProxyDeleted => IsPersian ? "کانفیگ ذخیره شده حذف شد" : "Saved config deleted";

        public static string ToastCustomProxyNotSaved => IsPersian ? "این کانفیگ در لیست ذخیره شده ها نیست" : "This config is not in the saved list";

        public static string AdapterLabel => IsPersian ? "آداپتور" : "ADAPTER";

        public static string AdapterDefault => IsPersian ? "پیش فرض" : "Default";

        public static string ConnectionRegionLabel => IsPersian ? "منطقه" : "REGION";
        public static string DomainLabel => IsPersian ? "دامنه" : "DOMAIN";
        public static string DomainHint => IsPersian ? "(اختیاری) مثلاً google.com، youtube.com" : "(Optional) e.g. google.com, youtube.com";
        public static string ConnectionRegionWarning => IsPersian ? "انتخاب یک منطقه ممکن است روی همه برنامه ها کار نکند." : "Choosing a region might not work on all programs.";

        public static string ConnRegionShort => IsPersian ? "منطقه اتصال" : "CONN-REGION";

        public static string MatchMakingRegion => IsPersian ? "منطقه مچ میکینگ" : "MATCH-MAKING REGION";

        public static string CountryEverywhere => IsPersian ? "همه جا" : "Everywhere";

        public static string CountryIran => IsPersian ? "ایران" : "Iran";

        public static string CountryUae => IsPersian ? "امارات" : "UAE";

        public static string RegionNorthAmerica => IsPersian ? "آمریکای شمالی" : "North America";

        public static string RegionSouthAmerica => IsPersian ? "آمریکای جنوبی" : "South America";

        public static string RegionEurope => IsPersian ? "اروپا" : "Europe";

        public static string RegionAsia => IsPersian ? "آسیا" : "Asia";

        public static string RegionAfrica => IsPersian ? "آفریقا" : "Africa";

        public static string RegionOceania => IsPersian ? "اقیانوسیه" : "Oceania";

        public static string OverlaySplitRegular => IsPersian ? "عادی" : "REGULAR";

        public static string Delete => IsPersian ? "حذف" : "Delete";

        public static string PinUnpin => IsPersian ? "سنجاق / برداشتن سنجاق" : "Pin / Unpin";

        public static string PinTopBar => IsPersian
            ? "نوار بالا را روی تب های اسپلیت تانلینگ، پروفایل ها، تنظیمات، اسکنر و درباره نگه می دارد"
            : "Keeps the readout bar on the split tunneling, profiles, settings, scanner and about tabs";

        public static string EditTooltip => IsPersian ? "ویرایش" : "Edit";

        // ── Settings - Start-up ──

        public static string SectionStartup     => IsPersian ? "اجرا"              : "START-UP";

        public static string LaunchOnStartup    => IsPersian ? "اجرا با ویندوز"    : "LAUNCH ON START-UP";

        public static string AutoConnect        => IsPersian ? "اتصال خودکار"      : "AUTO-CONNECT";

        public static string StartMinimized     => IsPersian ? "شروع کوچک شده"     : "START MINIMIZED";

        public static string MinimizeToTray     => IsPersian ? "کوچک کردن به tray" : "MINIMIZE TO TRAY";

        // ── Settings - Connection ──

        public static string SectionConnection  => IsPersian ? "اتصال"             : "CONNECTION";

        public static string SectionPersonalization => IsPersian ? "شخصی سازی" : "PERSONALIZATION";

        public static string SectionAdvancedSettings => IsPersian ? "تنظیمات پیشرفته" : "ADVANCED SETTINGS";

        public static string SectionLegacyModes => IsPersian ? "حالت های اتصال قدیمی" : "LEGACY CONNECTION MODES";
        
        public static string CustomConfigsTitle => IsPersian ? "کانفیگ های دلخواه" : "CUSTOM CONFIGS";
        public static string SavedConfigsTitle => IsPersian ? "کانفیگ های ذخیره شده" : "SAVED CONFIGS";

        public static string SavedConfigsEmpty => IsPersian ? "هنوز کانفیگی ذخیره نشده است" : "NO SAVED CONFIGS YET";

        public static string SavedConfigsImportPlaceholder => "vless:// / vmess:// / ...";

        public static string SubscriptionsTitle => IsPersian ? "اشتراک ها" : "SUBSCRIPTIONS";

        public static string SubscriptionsEmpty => IsPersian ? "هنوز اشتراکی اضافه نشده است" : "NO SUBSCRIPTIONS YET";

        public static string SubscriptionConfigsEmpty => IsPersian ? "این اشتراک کانفیگی ندارد" : "NO CONFIGS IN THIS SUBSCRIPTION";

        public static string SubscriptionLinkPlaceholder => "https://...";

        public static string SubscriptionPingAll => IsPersian ? "پینگ همه" : "PING ALL";

        public static string SubscriptionUdpPingAll => IsPersian ? "پینگ UDP همه" : "UDP PING ALL";

        public static string SubscriptionRefreshAll => IsPersian ? "به روزرسانی" : "REFRESH";

        public static string SubscriptionFallbackName(int index) => IsPersian ? $"اشتراک {index:00}" : $"SUB {index:00}";

        public static string ToastSubscriptionUnchanged => IsPersian ? "این اشتراک از قبل به روز است" : "The subscription is already up to date";

        public static string ToastSubscriptionRemoved => IsPersian ? "اشتراک حذف شد" : "Subscription removed";

        public static string SubscriptionDeleteConfirmTitle => IsPersian ? "حذف اشتراک" : "REMOVE SUBSCRIPTION";

        public static string SubscriptionDeleteConfirmMessage => IsPersian
            ? "«{0}» و {1} کانفیگ داخلش حذف شود؟ این کار قابل بازگشت نیست."
            : "Remove \"{0}\" and the {1} config(s) it holds? This cannot be undone.";

        public static string ToastSubscriptionFull => IsPersian ? "حداکثر ۱۰ اشتراک مجاز است" : "You can keep up to 10 subscriptions";

        public static string ToastSubscriptionDuplicate => IsPersian ? "این اشتراک از قبل در لیست است" : "This subscription is already in the list";

        public static string ToastSubscriptionInvalidUrl => IsPersian ? "یک لینک اشتراک http یا https وارد کنید" : "Enter an http(s) subscription link";

        public static string ToastSubscriptionNoConfigs => IsPersian ? "اشتراک هیچ کانفیگی برنگرداند" : "The subscription returned no configs";

        public static string ToastSubscriptionNotFound => IsPersian ? "اشتراک پیدا نشد" : "The subscription was not found";

        public static string ToastSubscriptionFetchFailed => IsPersian ? "دریافت اشتراک ناموفق بود" : "The subscription could not be fetched";

        public static string ToastSubscriptionPingFailed => IsPersian ? "پینگ اشتراک ناموفق بود" : "The subscription ping failed";

        public static string ToastSubscriptionPingDone => IsPersian ? "{0} از {1} کانفیگ پاسخ داد" : "{0} of {1} configs answered";

        public static string ToastSubscriptionPingTunnelsSkipped => IsPersian ? "{0} کانفیگ تونلی نادیده گرفته شد" : "{0} tunnel config(s) skipped";

        public static string ToastSubscriptionAddedCount => IsPersian ? "اشتراک با {0} کانفیگ اضافه شد" : "Subscription added with {0} configs";

        public static string ToastSubscriptionAddedLocal => IsPersian
            ? "اشتراک اضافه شد. کانفیگ ها را در کادر پایین وارد کنید."
            : "Subscription added. Paste its configs in the box below.";

        public static string ToastSubscriptionUpdatedCount => IsPersian ? "اشتراک با {0} کانفیگ به روز شد" : "Subscription updated with {0} configs";

        public static string SubscriptionAddToPool => IsPersian ? "افزودن به استخر" : "ADD TO THE POOL";

        public static string ToastSubscriptionPoolEnabled => IsPersian
            ? "این اشتراک هنگام اتصال اول از همه به روز و آزمایش می شود"
            : "This subscription will be refreshed and tested first when connecting";

        public static string ToastSubscriptionPoolDisabled => IsPersian
            ? "این اشتراک دیگر هنگام اتصال اول از همه آزمایش نمی شود"
            : "This subscription will no longer be used first when connecting";

        public static string ToastSubscriptionPoolFailed => IsPersian
            ? "ذخیره تنظیم استخر اشتراک ناموفق بود"
            : "The subscription pool setting could not be saved";

        public static string SubscriptionPoolWarningTitle => IsPersian ? "افزودن به استخر" : "ADD TO THE POOL";

        public static string SubscriptionPoolWarningBody => IsPersian
            ? "وقتی این گزینه روشن است، هر بار که وصل می شوید CrimsonX اول همین اشتراک را دوباره از لینکش می گیرد، سپس کانفیگ های تازه را قبل از کش محلی و منابع معمولی آزمایش می کند. اگر لینک کند باشد یا در دسترس نباشد، برنامه از کانفیگ های ذخیره شده قبلی استفاده می کند. اولین اتصال ممکن است طولانی تر شود، چون این اشتراک اول از همه آزمایش می شود و کانفیگ هایش در «کانفیگ های ذخیره شده» کپی نمی شوند. خاموش کردن این گزینه یا حذف اشتراک این رفتار را متوقف می کند."
            : "While this is on, CrimsonX refreshes this subscription from its link every time you connect, then tests the fetched configs before the local cache and the normal sources. If the link is slow or unreachable, the app falls back to the configs already stored. The first connection can take longer because this subscription is tested first, and its configs are not copied into SAVED CONFIGS. Turning this off or deleting the subscription stops it.";

        public static string SubscriptionPoolWarningBodyLocal => IsPersian
            ? "وقتی این گزینه روشن است، هر بار که وصل می شوید CrimsonX کانفیگ های ذخیره شده همین اشتراک محلی را مستقیم و قبل از کش محلی و منابع معمولی آزمایش می کند. هیچ چیزی از لینک گرفته نمی شود. اولین اتصال ممکن است طولانی تر شود، چون این اشتراک اول از همه آزمایش می شود و کانفیگ هایش در «کانفیگ های ذخیره شده» کپی نمی شوند. خاموش کردن این گزینه یا حذف اشتراک این رفتار را متوقف می کند."
            : "While this is on, CrimsonX tests this local subscription's stored configs directly, before the local cache and the normal sources. Nothing is fetched from a link. The first connection can take longer because this subscription is tested first, and its configs are not copied into SAVED CONFIGS. Turning this off or deleting the subscription stops it.";

        public static string SubscriptionPoolWarningDontShow => IsPersian
            ? "این هشدار دیگر نشان داده نشود"
            : "Don't show this warning again";

        public static string SubscriptionPoolWarningEnable => IsPersian ? "فعال کردن" : "ENABLE";

        public static string SubscriptionOnlineFilter => IsPersian ? "آنلاین" : "ONLINE";

        public static string SubscriptionLocalFilter => IsPersian ? "محلی" : "LOCAL";

        public static string SubscriptionAddLabel => IsPersian ? "افزودن" : "ADD";

        public static string SubscriptionsEmptyOnline => IsPersian ? "هنوز اشتراک آنلاینی اضافه نشده است" : "NO ONLINE SUBSCRIPTIONS YET";

        public static string SubscriptionsEmptyLocal => IsPersian ? "هنوز اشتراک محلی اضافه نشده است" : "NO LOCAL SUBSCRIPTIONS YET";

        public static string TtSubscriptionAdd => IsPersian ? "افزودن اشتراک جدید" : "Add a new subscription";

        public static string TtSubscriptionScrollLeft => IsPersian ? "نمایش اشتراک های قبلی" : "Scroll subscriptions left";

        public static string TtSubscriptionScrollRight => IsPersian ? "نمایش اشتراک های بعدی" : "Scroll subscriptions right";

        public static string TtSubscriptionEdit => IsPersian ? "ویرایش نام یا منبع این اشتراک" : "Edit this subscription's name or source";

        public static string SubscriptionEditorAddTitle => IsPersian ? "اشتراک جدید" : "NEW SUBSCRIPTION";

        public static string SubscriptionEditorEditTitle => IsPersian ? "ویرایش اشتراک" : "EDIT SUBSCRIPTION";

        public static string SubscriptionEditorAddOnlineTitle => IsPersian ? "اشتراک آنلاین جدید" : "NEW ONLINE SUBSCRIPTION";

        public static string SubscriptionEditorAddLocalTitle => IsPersian ? "اشتراک محلی جدید" : "NEW LOCAL SUBSCRIPTION";

        public static string SubscriptionEditorEditOnlineTitle => IsPersian ? "ویرایش اشتراک آنلاین" : "EDIT ONLINE SUBSCRIPTION";

        public static string SubscriptionEditorEditLocalTitle => IsPersian ? "ویرایش اشتراک محلی" : "EDIT LOCAL SUBSCRIPTION";

        public static string SubscriptionEditorNameLabel => IsPersian ? "نام" : "NAME";

        public static string SubscriptionEditorLinkLabel => IsPersian ? "لینک اشتراک (اختیاری)" : "SUBSCRIPTION LINK (OPTIONAL)";

        public static string SubscriptionEditorLocalLabel => IsPersian ? "کانفیگ ها" : "CONFIGS";

        public static string SubscriptionEditorNamePlaceholder => IsPersian ? "مثلاً ارائه دهنده من" : "e.g. My provider";

        public static string SubscriptionEditorLinkPlaceholder => "https://...";

        public static string SubscriptionEditorLocalPlaceholder => IsPersian
            ? "هر خط یک کانفیگ، یا یک کانفیگ JSON/OpenVPN چندخطی"
            : "One config per line, or a multi-line JSON/OpenVPN config";

        public static string SubscriptionEditorLinkHint => IsPersian
            ? "اگر لینک را خالی بگذارید، کانفیگ ها را خودتان به این اشتراک اضافه می کنید. با ذخیره، لینک دریافت و کانفیگ هایش ذخیره می شوند."
            : "Leave the link empty to add configs to this subscription yourself. When filled, the link is fetched and its configs are stored on save.";

        public static string SubscriptionEditorLocalHint => IsPersian
            ? "هر خط یک کانفیگ است. کانفیگ های چندخطی را با یک خط خالی از هم جدا کنید."
            : "Each line is one config. Separate multi-line configs with a blank line.";

        public static string SubscriptionEditorAdd => IsPersian ? "افزودن" : "ADD";

        public static string SubscriptionEditorFetching => IsPersian ? "در حال دریافت..." : "FETCHING...";

        public static string SubscriptionEditorErrorName => IsPersian ? "یک نام برای این اشتراک وارد کنید" : "Enter a name for this subscription";

        public static string SubscriptionEditorErrorLink => IsPersian ? "یک لینک اشتراک http یا https معتبر وارد کنید" : "Enter a valid http(s) subscription link";

        public static string SubscriptionEditorErrorFetch => IsPersian ? "دریافت اشتراک ناموفق بود" : "The subscription could not be fetched";

        public static string SubscriptionEditorErrorNoConfigs => IsPersian ? "این اشتراک هیچ کانفیگی برنگرداند" : "The subscription returned no configs";

        public static string SubscriptionEditorErrorLocalEmpty => IsPersian ? "حداقل یک کانفیگ معتبر وارد کنید" : "Enter at least one valid config";

        public static string SubscriptionEditorErrorLocalInvalid => IsPersian ? "{0} خط کانفیگ معتبر نیست" : "{0} line(s) are not valid configs";

        public static string SubscriptionEditorErrorDuplicateName => IsPersian ? "اشتراکی با این نام از قبل وجود دارد" : "A subscription with this name already exists";

        public static string SubscriptionEditorErrorDuplicateUrl => IsPersian ? "این لینک اشتراک از قبل در لیست است" : "This subscription link is already in the list";

        public static string ToastSubscriptionDuplicateName => IsPersian ? "این نام اشتراک قبلاً استفاده شده است" : "That subscription name is already in use";

        public static string ToastSubscriptionDuplicateUrl => IsPersian ? "این لینک اشتراک قبلاً اضافه شده است" : "That subscription link is already in the list";

        public static string ToastSubscriptionConfigsAdded => IsPersian ? "{0} کانفیگ اضافه شد" : "{0} config(s) added";

        public static string ToastSubscriptionConfigsDuplicate => IsPersian ? "این کانفیگ ها از قبل در این اشتراک هستند" : "Those configs are already in this subscription";

        public static string ToastSubscriptionConfigDeleted => IsPersian ? "کانفیگ از این اشتراک حذف شد" : "Config removed from this subscription";

        public static string ToastSubscriptionConfigDeleteFailed => IsPersian ? "حذف کانفیگ ناموفق بود" : "The config could not be removed";

        public static string ToastSubscriptionConfigRenamed => IsPersian ? "نام کانفیگ تغییر کرد" : "Config renamed";

        public static string ToastSubscriptionConfigRenameFailed => IsPersian ? "این کانفیگ قابل تغییر نام نیست" : "This config cannot be renamed";

        public static string ToastSubscriptionConfigUpdated => IsPersian ? "کانفیگ به روز شد" : "Config updated";

        public static string ToastSubscriptionConfigEditFailed => IsPersian ? "این کانفیگ به روز نشد" : "The config could not be updated";

        public static string TtSubscriptionConfigDelete => IsPersian ? "حذف این کانفیگ از اشتراک" : "Remove this config from the subscription";

        public static string TtSubscriptionLocalAdd => IsPersian ? "افزودن این کانفیگ ها به اشتراک" : "Add these configs to the subscription";

        public static string ToastConfigNotForXray => IsPersian ? "این کانفیگ در این بخش کار نمی کند؛ xray نمی تواند آن را اجرا کند: " : "This config cannot be used here - xray cannot dial it: ";

        public static string ToastFinalMaskDropped => IsPersian
            ? "xray ماسک نهایی این کانفیگ را رد کرد؛ بدون آن استفاده می شود: "
            : "Xray refused the final mask - using the config without it: ";

        public static string ToastNotSupportedPrefix => IsPersian ? "این کانفیگ در این بخش پشتیبانی نمی شود: " : "Config not supported in ";

        public static string PaneExitNode => IsPersian ? "نود خروجی" : "EXIT NODE";

        public static string PaneCustomConfig => IsPersian ? "کانفیگ دلخواه" : "CUSTOM CONFIG";

        public static string ShowIpsec => IsPersian ? "نمایش IKEv2" : "SHOW IKEv2";

        public static string HideIpsec => IsPersian ? "پنهان کردن IKEv2" : "HIDE IKEv2";

        public static string TtShowIpsec => IsPersian
            ? "دکمه ساخت پروفایل IKEv2 را در کانفیگ های دلخواه نشان بده یا پنهان کن"
            : "Show or hide the IKEv2 profile button in the custom configs";

        public static string TtIpsecProfile => IsPersian
            ? "ساخت پروفایل IKEv2 (نام کاربری/رمز یا کلید مشترک)"
            : "Build an IKEv2 profile (EAP-MSCHAPv2 or a pre-shared key)";

        public static string IpsecProfileTitle => IsPersian ? "پروفایل IKEv2" : "IKEV2 PROFILE";

        public static string IpsecMtuHint => IsPersian ? "پیش فرض 1400" : "Default 1400";

        public static string ToastIpsecEngineMissing => IsPersian
            ? "موتور IKEv2 نصب نشده است (crimsonipsec.exe)."
            : "The IKEv2 engine is not installed (crimsonipsec.exe).";

        public static string PerConfigAdapterTitle => IsPersian ? "آداپتور برای هر کانفیگ" : "PER-CONFIG ADAPTER";

        public static string AdapterTag => AdapterLabel;

        public static string PerConfigAdapterSlot(int slot) => IsPersian ? $"آداپتور کانفیگ {slot}" : $"Config {slot} — adapter";

        public static string TtPerConfigAdapter => IsPersian
            ? "آداپتور: برای هر کانفیگ دلخواه یک آداپتور انتخاب کنید. تا وقتی این گزینه روشن است، انتخاب های شما جای «اتصال به آداپتور» و «تعادل بار آداپتور ها» را می گیرد و آن دو خاموش می شوند. کانفیگی که آداپتورش خالی بماند از مسیر پیش فرض خارج می شود."
            : "ADAPTER: Pick one network adapter for each custom config. While this is on, those picks take the place of BIND ADAPTER and LOAD-BALANCE ADAPTERS, and both are switched off. A config left on Default uses the machine's default route.";


        public static string PingBtn => PingLabel;

        public static string ValidatingConfig => IsPersian ? "در حال بررسی..." : "VALIDATING...";

        public static string InvalidConfig => IsPersian ? "کانفیگ نامعتبر!" : "Invalid config!";

        public static string InvalidConfigReason => IsPersian ? "دلیل: " : "Reason: ";

        public static string TunnelCredsTitle => IsPersian ? "ورود اطلاعات اپن وی پی ان" : "OPENVPN CREDENTIALS";

        public static string TunnelCredsSubtitle => IsPersian
            ? "این کانفیگ نام کاربری و رمز عبور می خواهد:"
            : "This config asks for a username and password:";

        public static string TunnelCredsUser => IsPersian ? "نام کاربری" : "USERNAME";

        public static string TunnelCredsPass => IsPersian ? "رمز عبور" : "PASSWORD";

        public static string TunnelCredsRemember => IsPersian ? "برای همین کانفیگ ذخیره شود" : "Remember for this config";

        public static string TunnelCredsCancel => Cancel;

        public static string ToastTunnelNeedsCredentials => IsPersian
            ? "برای این کانفیگ اپن وی پی ان نام کاربری و رمز لازم است"
            : "This OpenVPN config needs a username and password";

        public static string ToastTunnelFailed => IsPersian
            ? "تانل اجرا نشد"
            : "The tunnel could not be started";

        public static string ToastTunEngineExited => IsPersian
            ? "موتور تانل متوقف شد و اتصال قطع شد"
            : "The tunnel engine stopped - the connection was dropped";

        public static string ToastTunnelServerSilent => IsPersian
            ? "سرور تانل پاسخ نداد"
            : "The tunnel server did not answer";

        public static string ToastTunnelLoginRejected => IsPersian
            ? "سرور نام کاربری یا رمز را نپذیرفت"
            : "The server rejected the username or password";

        public static string ToastTunnelEngineMissing => IsPersian
            ? "موتور تانل نصب نیست؛ برنامه را دوباره نصب کنید"
            : "The tunnel engine is missing - reinstall CrimsonX";

        public static string ToastTunnelConfigInvalid => IsPersian
            ? "این کانفیگ تانل اجرا نمیشود"
            : "This tunnel config could not be started";

        public static string ToastTunnelNoPort => IsPersian
            ? "پورت آزاد برای تانل پیدا نشد"
            : "No free local port for the tunnel";

        public static string ImportConfigTooltip => IsPersian
            ? "افزودن یک فایل کانفیگ (.ovpn / .conf / .json)"
            : "Add a config file (.ovpn / .conf / .json)";

        public static string ToastConfigUnreadable => IsPersian
            ? "این کانفیگ خوانده نشد؛ دوباره پیست کنید یا فایل آن را انتخاب کنید"
            : "This config could not be read - paste it again or pick its file";

        public static string ToastExitNodeFailed => IsPersian
            ? "نود خروجی پاسخ نداد؛ ترافیک روی xray است."
            : "The exit node did not answer - traffic stays on xray.";

        public static string ToastExitNodeLocationFailed => IsPersian
            ? "location پاسخ نداد - بازگشت به خودکار"
            : "Location failed - falling back to auto.";

        public static string ToastStillConnecting => IsPersian
            ? "در حال تلاش برای اتصال..."
            : "Still trying to connect...";

        public static string ToastNoFlowingConfig => IsPersian
            ? "هیچ کانفیگی داده منتقل نکرد؛ آداپتور دیگری را امتحان کنید یا نودهای دارای UDP را فعال کنید"
            : "No config carried data through this network - try another adapter or enable UDP capable nodes";

        public static string CustomXrayExit     => IsPersian ? "نود خروجی دلخواه" : "CUSTOM EXIT-NODE";

        public static string ExitNodePlaceholder => IsPersian ? "xray · openvpn · wireguard" : "xray · openvpn · wireguard";

        public static string AdapterBinding     => IsPersian ? "اتصال به آداپتور" : "BIND ADAPTER";

        public static string WarpProtocolLabel  => IsPersian ? "پروتکل" : "PROTOCOL";

        public static string WarpEngineLabel    => IsPersian ? "موتور" : "ENGINE";

        public static string WarpSettings       => IsPersian ? "تنظیمات WARP" : "WARP SETTINGS";

        public static string WarpSniLabel       => IsPersian ? "SNI سفارشی" : "CUSTOM SNI";

        public static string WarpConnectionsLabel => IsPersian ? "اتصال ها" : "CONNECTIONS";

        public static string WarpFamilyLabel    => IsPersian ? "نسخه IP" : "IP VERSION";

        public static string OverlayScanAdapters => IsPersian ? "اسکن آداپتورها" : "SCAN ADAPTERS";
        public static string ScanAdapters       => IsPersian ? "اسکن"            : "SCAN";

        public static string UdpAdapterBinding  => IsPersian ? "اتصال به آداپتور UDP" : "UDP ADAPTER BINDING";

        public static string DnsSettings        => IsPersian ? "تنظیمات DNS"       : "DNS SETTINGS";

        public static string AdBlocker          => IsPersian ? "مسدودکننده تبلیغات و ردیاب" : "AD AND TRACKER BLOCKER";

        public static string AllowLan           => IsPersian ? "اجازه اتصالات LAN" : "ALLOW LAN CONNECTIONS";

        public static string UpstreamDohUrl     => IsPersian ? "آدرس DoH بالادست"  : "UPSTREAM DOH URL";

        public static string SystemDns          => IsPersian ? "DNS سیستم"          : "SYSTEM DNS";

        public static string SystemDnsPrimary   => IsPersian ? "DNS اول"            : "PRIMARY DNS";

        public static string SystemDnsSecondary => IsPersian ? "DNS دوم"            : "SECONDARY DNS";

        public static string AddressIp          => IsPersian ? "آدرس/IP"           : "ADDRESS/IP";

        public static string Port               => IsPersian ? "پورت"              : "PORT";

        public static string Authentication     => IsPersian ? "احراز هویت"        : "AUTHENTICATION";

        public static string UdpScannerTitle => IsPersian ? "اسکنر" : "SCANNER";

        public static string TtUdpScanner => IsPersian ? "کانفیگ ها را با پروتکل انتخابی (TCP یا UDP) بررسی می کند تا بهترین نودها برای بازی و تماس صوتی پیدا شوند." : "Tests configs with the probe you pick - TCP or UDP - to find the best nodes for gaming and voice traffic.";

        public static string TtUdpScannerProtocol => IsPersian ? "TCP تاخیر واقعی را از طریق رله اندازه می گیرد؛ UDP مسیر UDP خود کانفیگ را بررسی می کند." : "TCP measures the real delay through the relay; UDP checks the config's own UDP path.";

        public static string UdpScannerAmount => IsPersian ? "تعداد کانفیگ ها" : "AMOUNT OF CONFIGS";

        public static string TtUdpScannerAmount => IsPersian ? "چند کانفیگ سالم باید جمع آوری شود." : "How many working configs the scan should collect.";

        public static string UdpScannerConcurrency => IsPersian ? "تست همزمان" : "CONCURRENT TESTING";

        public static string TtUdpScannerConcurrency => IsPersian ? "تعداد کانفیگ هایی که همزمان تست می شوند." : "How many configs are tested at the same time.";

        public static string UdpScannerDiscard => IsPersian ? "حذف بالاتر از" : "DISCARD HIGHER THAN";

        public static string TtUdpScannerDiscard => IsPersian ? "کانفیگ هایی که پینگ واقعی شان از این مقدار بیشتر باشد تا وقتی کانفیگ سریع تر پیدا شود نادیده گرفته می شوند و فقط در پایان برای پر کردن تعداد اضافه می شوند." : "Configs slower than this are held back while faster ones are found, and only added at the end to fill the amount.";

        public static string UdpScannerNoLimit => IsPersian ? "بدون محدودیت" : "No limit";

        public static string UdpScannerAdapter => IsPersian ? "آداپتور تست" : "TEST ADAPTER";

        public static string TtUdpScannerAdapter => IsPersian ? "تست ها از طریق این آداپتور شبکه انجام می شوند." : "Which network adapter the tests should go out through.";

        public static string UdpScannerStart => IsPersian ? "شروع تست" : "START TESTING";

        public static string UdpScannerStop => IsPersian ? "توقف" : "STOP";

        public static string UdpScannerStability => IsPersian ? "پایداری" : "STABILITY";

        public static string UdpScannerBoxConfigs => IsPersian ? "کانفیگ ها" : "CONFIGS";

        public static string UdpScannerSettings => NavSettings;

        public static string UdpScannerGraphTitle => IsPersian ? "نمودار" : "GRAPH";

        public static string UdpScannerTimeAxis => IsPersian ? "زمان" : "TIME";

        public static string TtUdpScannerStability => IsPersian ? "یک تست پایداری ۱۰ ثانیه ای روی این کانفیگ اجرا می کند (هر ۵۰۰ میلی ثانیه یک تست)، با همان پروتکلی که در بالا انتخاب شده است." : "Runs a 10 second stability test on this config (one probe every 500ms), over whichever protocol is picked above.";

        public static string TtUdpScannerCopy => IsPersian ? "کپی لینک اشتراک" : "Copy share link";

        public static string UdpScannerEmpty => IsPersian ? "هنوز کانفیگی تست نشده است" : "NO CONFIGS TESTED YET";

        public static string UdpScannerTesting => IsPersian ? "در حال تست" : "TESTING";

        public static string UdpScannerIdle => OptimizeReady;

        public static string UdpScannerScanning => IsPersian ? "اسکن {0}/{1} • {2}" : "SCAN {0}/{1} • {2}";

        public static string UdpScannerFound => IsPersian ? "تمام شد • {0} کانفیگ" : "DONE • {0} CONFIGS";

        public static string UdpScannerGoalNotReached => IsPersian ? "همه تست شد • {0}/{1}" : "ALL TESTED • {0}/{1}";

        public static string UdpScannerFoundPadded => IsPersian ? "تمام شد • {0} ({1} سریع)" : "DONE • {0} ({1} FAST)";

        public static string UdpScannerOverLimit => IsPersian ? "بالاتر از محدودیت پینگ" : "ABOVE THE DISCARD LIMIT";

        public static string UdpScannerDetailRealPing => IsPersian ? "پینگ واقعی {0} میلی ثانیه" : "REAL PING {0} ms";

        public static string UdpScannerDetailUdpPing => IsPersian ? "UDP {0} میلی ثانیه" : "UDP {0} ms";

        public static string UdpScannerNone => IsPersian ? "چیزی پیدا نشد" : "NOTHING FOUND";

        public static string UdpScannerStopped => IsPersian ? "اسکن متوقف شد" : "SCAN STOPPED";

        public static string UdpScannerStabilityRunning => IsPersian ? "تست پایداری {0}..." : "STABILITY TEST {0}...";

        public static string UdpScannerStabilityTesting => IsPersian ? "تست پایداری" : "STABILITY TEST";

        public static string UdpScannerStabilityResult => IsPersian ? "پایداری {0}٪ • میانگین {1} میلی ثانیه" : "STABILITY {0}% • {1} MS AVG";

        public static string UdpScannerStabilityDetail => IsPersian ? "UDP {0}٪ سالم • {1}/{2} • میانگین {3} • کمینه {4} • بیشینه {5} میلی ثانیه" : "UDP {0}% OK • {1}/{2} • AVG {3} ms • MIN {4} ms • MAX {5} ms";

        public static string UdpScannerStabilityDetailTcp => IsPersian ? "TCP {0}٪ سالم • {1}/{2} • میانگین {3} • کمینه {4} • بیشینه {5} میلی ثانیه" : "TCP {0}% OK • {1}/{2} • AVG {3} ms • MIN {4} ms • MAX {5} ms";

        public static string UdpScannerStabilityFailed => IsPersian ? "تست پایداری ناموفق بود" : "STABILITY TEST FAILED";

        public static string ScannerScan => ScanAdapters;

        public static string ScannerVia => IsPersian ? "از طریق" : "VIA";

        public static string ScannerDefaultRoute => IsPersian ? "مسیر پیش فرض" : "DEFAULT ROUTE";

        public static string ScannerAdapterNotUp => IsPersian ? "آداپتور بالا نیست" : "ADAPTER NOT UP";

        public static string UdpScannerGraphIdle => IsPersian ? "یک تست پایداری اجرا کنید" : "RUN A STABILITY TEST";

        public static string UdpScannerGraphLive => IsPersian ? "تست {0} • ناموفق {1} • آخرین {2} میلی ثانیه" : "PROBES {0} • LOSS {1} • LAST {2} MS";

        public static string OptimizeLabel => IsPersian ? "بهینه سازی" : "OPTIMIZE";

        public static string OptimizingLabel => IsPersian ? "در حال بهینه سازی" : "OPTIMIZING";

        public static string OptimizeReady => IsPersian ? "آماده" : "READY";

        public static string OptimizeOnConnect => IsPersian ? "بهینه سازی هنگام اتصال" : "OPTIMIZE ON CONNECT";

        public static string OptimizeAlternateMode => IsPersian ? "حالت جایگزین" : "ALTERNATE MODE";

        public static string OptimizeAdapter => AdapterLabel;

        public static string TtOptimizeAdapter => IsPersian ? "تست ها و اتصال برنامه های بهینه شده از این آداپتور انجام می شوند." : "Which adapter the tests and the optimized apps' connection should use.";

        public static string OptimizeRegion => ConnectionRegionLabel;

        public static string TtOptimizeRegion => IsPersian
            ? "بهینه سازی فقط از کانفیگ های این منطقه انجام می شود. گزینه «همه» هیچ فیلتر منطقه ای اعمال نمی کند؛ روسیه و بلاروس در هر حالت مسدود می مانند."
            : "Optimization only uses configs from this region. All applies no region filter; Russia and Belarus stay blocked either way.";

        public static string RegionAll => IsPersian ? "همه" : "All";

        public static string TtOptimize => IsPersian ? "سریع ترین کانفیگ پایدار را پیدا می کند و روی برنامه های انتخاب شده اعمال می کند." : "Finds the fastest stable config and applies it to the apps you choose.";

        public static string TtOptimizeGear => IsPersian ? "تنظیمات بهینه سازی" : "Optimization settings";

        public static string TtOptimizeOnConnect => IsPersian ? "هر بار که برنامه متصل می شود، بهینه سازی خودکار انجام شود." : "Start optimizing automatically every time the app connects.";

        public static string TtOptimizeAlternateMode => IsPersian ? "تست ها با تاخیر واقعی انجام می شوند، و برنده از طریق همان لوکیشن در نودهای خروجی زنجیره می شود." : "Tests with real delay instead of UDP, then chains the winner through that location in your exit nodes.";

        public static string TtOptimizeItem => IsPersian ? "ترافیک این برنامه از کانفیگ بهینه شده عبور کند (TCP و UDP)." : "Route this app through the optimized config (TCP and UDP).";

        public static string ToastOptimizeFailed => IsPersian ? "بهینه سازی ناموفق بود - کانفیگ پایداری پیدا نشد." : "Optimization failed - no stable config was found.";

        public static string ToastOptimizeReady => IsPersian ? "بهینه شد • {0} میلی ثانیه" : "Optimized • {0} ms";
        public static string ToastOptimizeFallback => IsPersian ? "بهترین گزینه • {0} میلی ثانیه • {1}٪ پایدار" : "Best available • {0} ms • {1}% stable";

        // ── Settings - System ──

        public static string DisableBackgroundChecks => IsPersian ? "غیرفعال کردن بررسی پس زمینه" : "DISABLE BACKGROUND CHECK";

        public static string DisableRefreshTimer     => IsPersian ? "غیرفعال کردن تعویض یکپارچه" : "DISABLE SEAMLESS SWAP";

        public static string SectionSystem      => IsPersian ? "سیستم"             : "SYSTEM";

        public static string LanguageSetting    => IsPersian ? "زبان"              : "LANGUAGE";

        public static string DebugMode          => IsPersian ? "حالت دیباگ"        : "DEBUG MODE";

        public static string DesktopShortcut    => IsPersian ? "میانبر دسکتاپ"     : "DESKTOP SHORTCUT";

        public static string StartMenuShortcut  => IsPersian ? "میانبر منوی استارت" : "START MENU SHORTCUT";

        public static string LblLanguageName => IsPersian ? "فارسی" : "ENGLISH";

        public static string ClearWorkingCache  => IsPersian ? "پاکسازی دیتای تست شده" : "CLEAR WORKING CACHE";

        public static string ClearFetchedCache  => IsPersian ? "پاکسازی دیتای دریافتی" : "CLEAR FETCHED CACHE";

        public static string TtClearWorkingCache => IsPersian ? "حافظه پنهان در حال کار (Working Cache) را پاک می کند." : "Clears the active working cache.";
        public static string TtClearFetchedCache => IsPersian ? "حافظه پنهان کانفیگ های دریافت شده را پاک می کند." : "Clears the fetched configurations cache.";

        public static string ToastCacheCleared  => IsPersian ? "کش پاک شد." : "Cache cleared.";

        public static string ToastCacheClearFailed => IsPersian ? "پاک کردن کش ناموفق بود." : "Failed to clear cache.";

        // ── System Tray ──

        public static string TrayClose          => IsPersian ? "خروج"       : "EXIT";

        public static string TrayShowWindow     => IsPersian ? "نمایش پنجره"       : "SHOW WINDOW";

        // ── Themes ──

        public static string ChooseAColour      => IsPersian ? "یک رنگ انتخاب کنید" : "CHOOSE A COLOUR";

        public static string ColorCrimson       => IsPersian ? "قرمز شرابی" : "CRIMSON";

        public static string ColorBlue          => IsPersian ? "آبی" : "BLUE";

        public static string ColorPurple        => IsPersian ? "بنفش" : "PURPLE";

        public static string ColorGreen         => IsPersian ? "سبز" : "GREEN";

        public static string ColorPink          => IsPersian ? "صورتی" : "PINK";

        public static string ColorYellow        => IsPersian ? "زرد" : "YELLOW";
        
        public static string ThemePauseGlows => IsPersian ? "توقف" : "PAUSE";

        public static string ThemeDisableGlows => IsPersian ? "غیرفعال" : "DISABLE";

        public static string ThemeManageGlow => IsPersian ? "مدیریت پس زمینه" : "MANAGE GLOW";

        public static string ThemePauseAllAnimations => IsPersian ? "توقف همه انیمیشن ها" : "PAUSE ALL ANIMATIONS";

        public static string AccentColor => IsPersian ? "رنگ اصلی" : "ACCENT COLOR";

        public static string BackgroundGlowSetting => IsPersian ? "تنظیمات درخشش پس زمینه" : "BACKGROUND GLOW SETTING";

        public static string DisableAllAnimations => IsPersian ? "غیرفعال کردن همه انیمیشن ها" : "DISABLE ALL ANIMATIONS";

        // ── About ──

        public static string AboutVersion       => IsPersian ? "نسخه"              : "VERSION";

        public static string CheckForUpdates    => IsPersian ? "بررسی برای آپدیت"  : "CHECK FOR UPDATES";

        public static string UpdateChecking     => IsPersian ? "در حال بررسی برای آپدیت..." : "CHECKING FOR UPDATES...";

        public static string UpdateLatest       => IsPersian ? "آخرین نسخه نصب شده است" : "LATEST VERSION INSTALLED";

        public static string UpdateBadgeAvailable   => IsPersian ? "آپدیت جدید موجود است" : "NEW UPDATE AVAILABLE";
        public static string UpdateBadgeDownloading => IsPersian ? "در حال دانلود آپدیت"   : "DOWNLOADING UPDATE";
        public static string UpdateBadgeExtracting  => IsPersian ? "در حال استخراج آپدیت"  : "EXTRACTING UPDATE";

        // ── Settings - Load-balanced adapters ──

        public static string LoadBalanceAdaptersTitle => IsPersian ? "تعادل بار آداپتور ها" : "LOAD-BALANCE ADAPTERS";
        public static string LoadBalancePolicyTitle    => IsPersian ? "سیاست تعادل بار"     : "ADAPTER BALANCING POLICY";
        public static string LoadBalanceAddAdapter     => IsPersian ? "افزودن آداپتور"       : "+ ADD ADAPTER";

        public static string TtLbRemoveAdapter => IsPersian
            ? "این آداپتور را از فهرست بردارید؛ آداپتورهای پایین تر یک پله بالا می آیند."
            : "Take this adapter out of the list - the rows below it move up one.";

        public static string TtLoadBalanceAdapters => IsPersian
            ? "اتصال خود را روی آداپتورهای شبکهٔ مختلف تعادل بار کنید. سیاست تعادل باری که در این گزینه تنظیم می شود، گزینهٔ «LOAD-BALANCE» در تنظیمات را بازنویسی می کند."
            : "Load-balance your connection over different network adapters. The load-balance policy set in this option overwrites the \"LOAD-BALANCE\" option in settings.";

        public static string UdpCapableNodesTitle => IsPersian ? "نود های دارای UDP" : "UDP CAPABLE NODES";

        public static string TtUdpCapableNodes => IsPersian
            ? "فقط به نود هایی وصل شو که تست UDP را پاس می کنند. با خاموش کردن این گزینه، تست UDP هنگام اتصال و در تست های پس زمینه انجام نمی شود."
            : "Only connect to nodes that pass a UDP test. Turn this off to skip the UDP check during the connection and the background testing.";

        public static string DummyXrayConfigTitle => IsPersian ? "کانفیگ آزمایشی Xray" : "DUMMY XRAY CONFIG";

        public static string TtDummyXrayConfig => IsPersian
            ? "یک سرور VLESS محلی اجرا می کند و برنامه را از طریق آن وصل می کند."
            : "Runs a local VLESS server and connects the app through it.";

        public static string ToastDummyXrayBusy => IsPersian
            ? "اول اتصال فعلی را قطع کنید."
            : "Disconnect the current connection first.";

        public static string ToastDummyXrayConnected => IsPersian
            ? "با کانفیگ آزمایشی Xray متصل شد."
            : "Connected with dummy Xray config.";

        public static string ToastDummyXrayBindFallback => IsPersian
            ? "آداپتور Bind Adapter در دسترس نیست؛ از مسیر پیش فرض استفاده شد."
            : "Bind Adapter is unavailable; using the default route.";

        public static string TtAdapterBalancePolicy => IsPersian
            ? "نحوهٔ نوبت گیری آداپتورها: نوبتی هر اتصال جدید را به آداپتور بعدی می سپارد، تصادفی برای هر اتصال یکی را برمی گزیند، کمترین پینگ آداپتوری را که سریع تر پاسخ داده و کمترین بار کم ارتباط ترین آداپتور را نگه می دارد."
            : "How the adapters take turns: ROUND ROBIN hands each new connection to the next adapter, RANDOM picks one for it, LEAST PING stays on the adapter that answers fastest and LEAST LOAD on the one that is least busy.";

        public static string AdapterSlot(int slot) => IsPersian ? $"آداپتور {slot:00}" : $"ADAPTER {slot:00}";

        public static string LoadBalancePolicyName(string tag) => tag switch
        {
            "leastload"  => "LEAST LOAD",
            "roundrobin" => "ROUND ROBIN",
            "leastping"  => "LEAST PING",
            "random"     => "RANDOM",
            _            => (tag ?? "").ToUpperInvariant()
        };

        public static string UpdateAutoTitle    => IsPersian ? "آپدیت موجود است" : "UPDATE AVAILABLE";

        public static string UpdateAutoMsg      => IsPersian ? "نسخه جدید (v{0}) آماده نصب است! مایلید الان آپدیت کنید؟" : "A new version of CrimsonX (v{0}) is ready to install! Would you like to update now?";

        public static string UpdateManualTitle  => IsPersian ? "نیاز به آپدیت دستی" : "MANUAL UPDATE REQUIRED";

        public static string UpdateManualMsg    => IsPersian ? "نسخه v{0} موجود است! نسخه فعلی شما برای آپدیت خودکار خیلی قدیمی است. لطفا آخرین نسخه را از گیت هاب دانلود کنید." : "CrimsonX v{0} is available! Your current version is too old to safely auto-update. Please download the latest release from GitHub.";
        
        public static string BtnUpdateNow       => IsPersian ? "همین الان آپدیت کن" : "UPDATE NOW";

        public static string BtnDownloadGithub  => IsPersian ? "دانلود از گیت هاب" : "DOWNLOAD FROM GITHUB";

        public static string BtnChangeLog       => IsPersian ? "تغییرات" : "CHANGE LOG";

        public static string AboutCreator => IsPersian ? "سازنده: RichTitan" : "Creator: @RichTitan";

        public static string AboutLicense => IsPersian ? "لایسنس: PolyForm Strict 1.0.0" : "License: PolyForm Strict 1.0.0";

        public static string EulaTitle => IsPersian ? "توافق نامه مجوز کاربر نهایی" : "END USER LICENSE AGREEMENT";

        public static string EulaIntro => IsPersian
            ? "با کلیک روی «می پذیرم»، با توافق نامه مجوز کاربر نهایی زیر موافقت می کنید. در صورت عدم موافقت، برنامه بسته می شود."
            : "By clicking I ACCEPT, you agree to the End User License Agreement below. If you do not agree, the application will close.";

        public static string EulaAccept => IsPersian ? "می پذیرم" : "I ACCEPT";

        public static string EulaDecline => IsPersian ? "نمی پذیرم" : "DECLINE";

        public static string EulaClose => IsPersian ? "بستن" : "CLOSE";

        public static string EulaView => IsPersian ? "مشاهده EULA" : "VIEW EULA";

        public static string DonationsTitle     => IsPersian ? "حمایت مالی"         : "DONATIONS";

        public static string DonationsDesc      => IsPersian ? "اگر می خواهید از من یا پروژه حمایت کنید، می توانید با ارسال مبلغ دلخواه به یکی از آدرس های کیف پول زیر این کار را انجام دهید،" : "if u want to support me or the project you can do so by sending your desired amount to one of these wallet addresses,";

        public static string DonateCardTitle      => IsPersian ? "اهدا با کارت بانکی" : "DONATE WITH CREDIT CARD";

        public static string WalletAddressesTitle => IsPersian ? "آدرس های کیف پول" : "WALLET ADDRESSES";

        public static string OtherApps          => IsPersian ? "سایر برنامه ها" : "OTHER APPS";

        public static string ChangeLogsTitle    => IsPersian ? "تغییرات نسخه ها" : "CHANGE LOGS";

        public static string ChangeLogsOpen     => IsPersian ? "مشاهده در گیت هاب" : "OPEN ON GITHUB";

        public static string ChangeLogsLoading  => IsPersian ? "در حال دریافت تغییرات..." : "LOADING CHANGE LOGS...";

        public static string ChangeLogsEmpty    => IsPersian ? "تغییراتی ثبت نشده است." : "NO RELEASES FOUND.";

        public static string ChangeLogsFailed   => IsPersian ? "دریافت تغییرات ناموفق بود." : "COULD NOT LOAD CHANGE LOGS.";

        public static string ChangeLogsRetry    => IsPersian ? "تلاش دوباره" : "RETRY";

        // ── Common UI Buttons & Actions ──

        public static string Save               => IsPersian ? "ذخیره"             : "SAVE";

        public static string Cancel             => IsPersian ? "لغو"               : "CANCEL";

        public static string Submit             => IsPersian ? "ثبت"               : "SUBMIT";

        public static string SaveToPoolTooltip => IsPersian
            ? "این کانفیگ را در فهرست کانفیگ های ذخیره شده نگه می دارد."
            : "Stores this config in SAVED CONFIGS.";

        public static string SubmitTooltip => IsPersian
            ? "کانفیگ این کادر را اعمال می کند، بدون آنکه در فهرست کانفیگ های ذخیره شده ذخیره شود."
            : "Applies the config in this box without adding it to SAVED CONFIGS.";

        public static string Clear              => IsPersian ? "پاک کردن"          : "CLEAR";
        
        public static string Create             => IsPersian ? "ایجاد"             : "CREATE";

        public static string Add                => IsPersian ? "افزودن"             : "ADD";

        public static string Edit               => IsPersian ? "ویرایش"             : "EDIT";

        public static string Browse             => IsPersian ? "مرور"               : "BROWSE";

        public static string Yes => IsPersian ? "بله" : "YES";

        public static string No => IsPersian ? "خیر" : "NO";

        // ── Toasts ──

        public static string ToastUpdateCancelled => IsPersian ? "آپدیت لغو شد." : "Update cancelled.";

        public static string ToastLatestVersion => IsPersian ? "شما از قبل آخرین نسخه را دارید!" : "You are already on the latest version!";

        public static string ToastXrayRejected => IsPersian ? "کانفیگ Xray رد شد. " : "Xray config rejected. ";

        public static string ToastFailedImport => IsPersian ? "وارد کردن JSON ناموفق بود." : "Failed to import JSON.";

        public static string ToastTaskFailed => IsPersian ? "عملیات ناموفق بود: " : "Task failed: ";

        public static string ToastShortcutCreated => IsPersian ? "شورتکات با موفقیت ایجاد شد!" : "Shortcut created successfully!";

        public static string ToastShortcutFailed => IsPersian ? "ایجاد شورتکات ناموفق بود." : "Failed to create shortcut.";

        public static string ToastReconnectChanges  => IsPersian ? "لطفا برای اعمال تغییرات مجددا متصل شوید." : "Please reconnect to apply the changes.";

        public static string ToastSaved             => IsPersian ? "تغییرات ذخیره شد!" : "Changes saved!";

        public static string ToastCopiedToClipboard => IsPersian ? "کپی شد!" : "Copied to clipboard!";

        public static string ToastAdapterNotAvailable => IsPersian ? "آداپتور انتخاب شده در دسترس نیست!" : "Selected adapter is not available!";

        public static string ToastAdapterNoLongerAvail => IsPersian ? "آداپتور شبکه قبلی شما دیگر در دسترس نیست." : "Your previously selected network adapter is no longer available.";

        public static string ToastLoadBalanceNeedsTwoAdapters => IsPersian ? "برای تعادل بار حداقل دو آداپتور انتخاب کنید." : "Pick at least two adapters to load-balance over.";

        public static string ToastLoadBalanceAdaptersMissing => IsPersian
            ? "آداپتورهای تعادل بار انتخاب شده دیگر در دسترس نیستند؛ از مسیر پیش فرض شبکه استفاده می شود."
            : "The selected load-balance adapters are no longer available - using the default network route.";

        public static string ToastDirectUdpAdapterFallback => IsPersian ? "آداپتور UDP مستقیم قبلی شما دیگر در دسترس نیست. با آداپتور پیش فرض ادامه می دهیم." : "Your Direct UDP adapter is no longer available. Continuing with the default adapter.";

        public static string ToastEngineStartFailedPrefix => IsPersian ? "خطا در شروع موتور: " : "Engine start failed: ";

        public static string ToastInvalidDnsPrimary => IsPersian ? "لطفاً یک آدرس IPv4 معتبر برای DNS اول وارد کنید." : "Please enter a valid IPv4 address for the primary DNS.";

        public static string ToastInvalidDnsSecondary => IsPersian ? "لطفاً یک آدرس IPv4 معتبر برای DNS دوم وارد کنید." : "Please enter a valid IPv4 address for the secondary DNS.";

        public static string ToastUsernameEmpty => IsPersian ? "لطفاً نام کاربری را وارد کنید." : "Please enter a username.";

        public static string ToastLanAuthSaved => IsPersian ? "اطلاعات ورود ذخیره شد." : "Credentials saved.";

        public static string ToastUpdateCheckTimeout => IsPersian ? "اتصال هنگام بررسی بروزرسانی قطع شد. پس از اتصال به برنامه دوباره تلاش کنید." : "Connection timed out while checking for updates. Try again after connecting to the app.";

        public static string ToastUpdateDownloadTimeout => IsPersian ? "اتصال هنگام دانلود بروزرسانی قطع شد. پس از اتصال به برنامه دوباره تلاش کنید." : "Connection timed out while downloading the update. Try again after connecting to the app.";

        public static string ToastUpdateFailedPrefix => IsPersian ? "خطا در بروزرسانی: " : "Failed to update: ";

        public static string ToastUpdateCopyFailed => IsPersian ? "بروزرسانی دانلود شد ولی جایگزینی انجام نشد؛ دوباره تلاش کنید." : "The update downloaded but its files were not copied into place. Try again.";

        public static string ToastNewUpdateAvailable => IsPersian ? "بروزرسانی جدید در دسترس است" : "New update available";

        public static string ToastVpnInUse => IsPersian ? "آداپتور VPN از قبل توسط برنامه دیگری در حال استفاده است!" : "VPN adapter is already in use by another app!";

        public static string ToastModeSwitchFailed => IsPersian ? "تعویض حالت ناموفق بود." : "Mode switch failed.";

        public static string ToastStartVpnFailed => IsPersian ? "راه اندازی VPN ناموفق بود." : "Failed to start VPN.";

        public static string ToastWarpStartFailed => IsPersian ? "Cloudflare WARP شروع نشد. اتصال خود را بررسی کنید یا WARP را خاموش کنید و دوباره تلاش کنید." : "Cloudflare WARP could not start. Check your connection or turn WARP off and try again.";

        public static string ToastWarpConnectionLost => IsPersian ? "اتصال Cloudflare WARP قطع شد." : "Cloudflare WARP connection was lost.";

        public static string ToastWarpIpv6Unreachable => IsPersian
            ? "IPv6 روی این شبکه در دسترس نیست؛ WARP برای این اتصال از هر دو نسخه استفاده می کند."
            : "IPv6 is not reachable on this network; Cloudflare WARP is using both stacks for this connection.";

        public static string ToastIpsecWarpFallback => IsPersian ? "IKEv2 نتوانست از WARP استفاده کند؛ این بار مستقیم تلاش می شود." : "IKEv2 could not use WARP; retrying directly.";

        // ── Tooltips ──

        public static string TtWarpTile => IsPersian
            ? "همه ترافیک کانفیگ و تونل را از Cloudflare WARP عبور بده."
            : "Route all config and tunnel traffic through Cloudflare WARP.";

        public static string TtWarpProtocol => IsPersian
            ? "پروتکل اتصال موتور WARP به Cloudflare WARP را انتخاب می کند. MASQUE HTTP/2 پیش فرض است."
            : "Chooses the protocol the WARP engine uses to reach Cloudflare WARP. MASQUE HTTP/2 is the default.";

        public static string TtWarpEngine => IsPersian
            ? "موتور تونل Cloudflare WARP را انتخاب می کند: Aether یا usque. usque فقط MASQUE HTTP/2 و HTTP/3 را پشتیبانی می کند."
            : "Chooses the WARP tunnel engine: Aether or usque. usque supports only MASQUE HTTP/2 and HTTP/3.";

        public static string TtWarpSettings => IsPersian
            ? "پروتکل، SNI و نسخه IP که موتور WARP برای رسیدن به Cloudflare WARP استفاده می کند."
            : "The protocol, SNI and IP version the WARP engine uses to reach Cloudflare WARP.";

        public static string TtWarpSni => IsPersian
            ? "نامی که دست دادن MASQUE در ClientHello می فرستد. پیش فرض Aether یعنی www.cloudflare.com روی برخی شبکه ها مسدود است؛ CrimsonX برای هر دو موتور Aether و usque مقدار chatgpt.com را می فرستد؛ نام speed.cloudflare.com روی برخی شبکه ها رد می شود. روشن کنید تا نام دیگری بدهید."
            : "The name the MASQUE handshakes put in their ClientHello. Aether's own default, www.cloudflare.com, is blocked on some networks; CrimsonX sends chatgpt.com for both Aether and usque, while speed.cloudflare.com is rejected on some networks. Turn this on to send a name of your own.";

        public static string TtWarpConnections => IsPersian
            ? "تعداد اتصال های MASQUE موازی برای موتور usque را انتخاب می کند (۱ تا ۸). Aether این گزینه را نادیده می گیرد."
            : "Chooses how many parallel MASQUE connections the usque engine multiplexes (1 to 8). Aether ignores this setting.";

        public static string TtWarpFamily => IsPersian
            ? "IPv4، IPv6 یا هر دو. با آداپتور مقید، IPv6 نشانی IPv6 همان آداپتور را مقید می کند و آداپتوری که IPv6 ندارد هر دو نسخه را روی IPv4 اسکن می کند."
            : "IPv4, IPv6, or both. With an adapter bound, IPv6 binds that adapter's IPv6 address; an adapter without one scans both stacks over its IPv4 address.";

        public static string TtLbPolicy         => IsPersian ? "کنترل نحوه توزیع اتصالات توسط Xray بین پروکسی های شما." : "Controls how Xray distributes connections across your proxy nodes.";

        public static string TtLbLeastLoad      => IsPersian ? "هر اتصال جدید را به کم بارترین پروکسی هدایت می کند. بهترین برای ترافیک ترکیبی با حجم های متغیر." : "Distributes each new connection to the least-loaded proxy node. Best for mixed traffic with varying connection size.";

        public static string TtLbRoundRobin     => IsPersian ? "اتصالات را به طور مساوی و به ترتیب بین پروکسی ها توزیع می کند. مناسب برای توزیع پایدار و یکنواخت." : "Distributes connections evenly across all proxy nodes in order, cycling through them one by one. Good for consistent, equal distribution.";

        public static string TtLbLeastPing      => IsPersian ? "پروکسی با کمترین پینگ اخیر را انتخاب می کند. بهترین برای ترافیک حساس به تأخیر." : "Picks the proxy node with the lowest recent ping. Best for latency-sensitive traffic.";

        public static string TtLbRandom         => IsPersian ? "برای هر اتصال یک پروکسی تصادفی انتخاب می کند. در طول زمان از نظر آماری یکنواخت است اما نسبت به حالت چرخشی واریانس بیشتری دارد." : "Picks a proxy node at random for each new connection. Statistically even over time but with more variance than Round Robin.";

        public static string TtLanAuth          => IsPersian
            ? "اگر فعال باشد، دستگاه های روی شبکه باید نام کاربری و رمز عبور وارد کنند تا از این پروکسی استفاده کنند. فقط در حالت پروکسی و Clear Proxy اعمال می شود."
            : "When enabled, devices on the network must supply a username and password to use this proxy. Only applies in Proxy and Clear Proxy mode.";

        public static string SplitTunnelDirectUDPTooltip => IsPersian ? "این گزینه می تواند به بازی های ویدیویی، چت صوتی دیسکورد یا سایر پلتفرم های وابسته به UDP کمک کند. ترافیک UDP را مستقیم و بدون عبور از شبکه پروکسی به اینترنت ارسال می کند. این ترافیک تونل نخواهد شد، بنابراین این گزینه ناشناس بودن را کاهش می دهد." : "This option could help with Games or Discord Voice Chat or other UDP dependant platforms. Bypass the proxy and route all UDP traffic directly to the internet adapter. UDP traffic will not be tunneled, so this option reduces anonymity.";

        public static string TtCustomXray   => IsPersian ? "یک نود خروجی شخصی تنظیم کنید تا ترافیک از آن عبور کند و وب سایت ها آدرس IP آن را ببینند. با فلش یکی از کانفیگ های ذخیره شده را انتخاب کنید یا یک کانفیگ xray، سینگ باکس، اپن وی پی ان یا وایرگارد را پیست کنید؛ دکمه + فایل را وارد می کند و SAVE آن را در کانفیگ های ذخیره شده نگه می دارد. کانفیگ های OpenVPN و WireGuard فقط در حالت VPN زنجیره می شوند." : "Configure a custom proxy node to act as your exit node. Traffic will be routed through this server, and websites will see its IP address. Pick one of your saved configs with the arrow, or paste any xray / sing-box / OpenVPN / WireGuard config: + imports a file and SAVE keeps it in your saved configs. OpenVPN and WireGuard exit nodes chain in VPN Mode only.";

        public static string TtAdapterBinding => IsPersian ? "کل ترافیک پروکسی را مجبور می کند منحصراً از طریق آداپتور شبکه انتخاب شده خارج شود. " : "Forces all proxy traffic to exclusively exit through the selected network adapter. ";

        public static string TtUdpAdapterBinding => IsPersian ? "آداپتوری را انتخاب کنید تا ترافیک UDP مستقیم از یک کارت شبکه مشخص خارج شود." : "Select an adapter to force direct UDP traffic through a specific network interface.";

        public static string TtDnsSettings  => IsPersian ? "تنظیمات DNS رمزگذاری شده را کنترل می کند. DoH: DNS را از طریق HTTPS رمزگذاری می کند تا نشت و سانسور کاهش یابد؛ برای حالت پروکسی (Xray) و VPN (sing-box) اعمال می شود. DNS سیستم: DNS آداپتور شبکه اصلی ویندوز را هنگام اتصال تغییر می دهد تا پروکسی بتواند بوت استرپ کند؛ پس از قطع اتصال یا بستن برنامه بازگردانده می شود." : "Controls encrypted DNS settings. DoH: resolves DNS over HTTPS to reduce leaks and censorship; applies in proxy mode (Xray) and VPN mode (sing-box). System Proxy DNS: changes the Windows DNS on your main adapter at connect time so the proxy can bootstrap; restored on disconnect or app close.";

        public static string TtAdBlocker    => IsPersian ? "مسدود کردن درخواست ها به دامنه های شناخته شده تبلیغات و ردیاب ها قبل از خروج از رایانه شما. Xray دامنه های مطابق را به یک خروجی مسدودکننده (freedom با قانون firewall) هدایت می کند. فقط بر ترافیک عبوری از پروکسی محلی تأثیر می گذارد، نه برنامه هایی که از اسپلیت تانل عبور نمی کنند." : "Drop requests to known ad and tracker domains before they leave your PC. Xray routes matching domains to a blocking outbound (a freedom outbound with a firewall rule). Only affects traffic going through the local proxy—not apps on split-tunnel bypass.";

        public static string TtAllowLan     => IsPersian ? "به دستگاه های دیگر در شبکه خود اجازه دهید از این رایانه به عنوان پروکسی استفاده کنند. وقتی روشن است، پروکسی محلی روی تمام رابط ها (0.0.0.0) گوش می دهد؛ وقتی خاموش است، فقط همین دستگاه (127.0.0.1) می تواند متصل شود. فقط در شبکه هایی که به آنها اعتماد دارید روشن کنید." : "Let other devices on your network use this PC as a proxy. When on, the local proxy listens on all interfaces (0.0.0.0); when off, only this machine (127.0.0.1) can connect. Turn on only on networks you trust.";

        public static string TtLanguage     => IsPersian ? "تغییر زبان برنامه. برای اعمال کامل تغییرات ممکن است نیاز به باز کردن مجدد برنامه باشد." : "Change the application language. Reopening the app may be required for all changes to take effect.";

        public static string TtDebugMode    => IsPersian ? "گزارش های زنده Xray و sing-box را در لحظه ضبط می کند. برای عیب یابی در هنگام قطع اتصال مفید است. تأثیری بر مسیریابی یا امنیت ندارد." : "Captures live logs from Xray and sing-box. Helpful for diagnosing issues when something fails to connect. Does not change routing or security.";

        public static string TtSystemDns    => IsPersian
            ? "DNS ویندوز آداپتور شبکه اصلی را هنگام اتصال تغییر می دهد تا پروکسی بتواند از آن استفاده کند. پس از قطع اتصال یا بستن برنامه، DNS قبلی بازگردانده می شود."
            : "Changes the Windows DNS of your main network adapter when you connect, so the proxy bootstrap benefits from it. Restored to original on disconnect or app close.";
        
        public static string TtProxyMode => IsPersian ? "ترافیک سیستم را از طریق یک پروکسی محلی هدایت میکند. ایده آل برای عبور از فیلترینگ بدون تغییر مسیر کل سیستم." : "Routes system traffic through a local proxy. Ideal for bypassing censorship without changing global system routing.";

        public static string TtVpnMode => IsPersian ? "تمام ترافیک سیستم را به یک کارت شبکه مجازی هدایت میکند تا به اجبار همه برنامه ها از پروکسی عبور کنند." : "Routes all system traffic through a virtual network interface (TUN), forcing all applications to use the proxy.";

        public static string TtClearProxy => IsPersian ? "پروکسی سیستم را غیرفعال میکند اما پورت محلی را باز نگه میدارد، بنابراین میتوانید برنامه ها را به صورت دستی تنظیم کنید تا از پروکسی استفاده کنند." : "Disables the system proxy but keeps the local port open, so you can manually configure specific applications to use the proxy.";
        
        public static string TtSplitDis     => IsPersian ? "اسپلیت تانل غیرفعال است." : "Split tunneling is disabled.";

        public static string StartupTabLabel => IsPersian ? "تب شروع" : "START-UP TAB";
        public static string TtStartupTab => IsPersian ? "انتخاب تبی که برنامه در هنگام شروع نمایش می دهد." : "Choose which tab the app opens on launch.";
        public static string TabAppsGames => NavAppsGames;

        public static string TtLaunchOnStartup => IsPersian ? "اجرای خودکار برنامه هنگام ورود به ویندوز." : "Automatically launch the application when Windows starts.";

        public static string TtAutoConnect => IsPersian ? "اتصال خودکار به شبکه پروکسی هنگام اجرای برنامه." : "Automatically connect to the proxy network when the application is launched.";

        public static string TtStartMinimized => IsPersian ? "اجرای برنامه به صورت کوچک شده (مخفی)." : "Start the application minimized in the background.";

        public static string TtMinimizeToTray => IsPersian ? "کوچک کردن برنامه در سینی سیستم به جای نوار وظیفه." : "Minimize the application to the system tray instead of the taskbar.";

        public static string TtPingRefresh => IsPersian ? "برای به روزرسانی پینگ کلیک کنید" : "Click to refresh ping";
        
        public static string TtSavedConfigs => IsPersian
            ? "کانفیگ های ذخیره شده همان لیستی هستند که تب برنامه ها و بازی ها از آن انتخاب می کند. با پینگ هر کانفیگ را آزمایش کنید، با کلیک روی ردیف یا آیکون کپی آن را کپی کنید و با سطل زباله از لیست حذف کنید."
            : "The saved configs the apps and games tab picks from. PING tests one, clicking the row or the copy icon copies it, and the trash button removes it from the list.";

        public static string TtSavedConfigsAdd => IsPersian ? "این کانفیگ را در لیست ذخیره کن" : "Save this config to the list";

        public static string TtSavedConfigsPing => IsPersian ? "آزمایش این کانفیگ" : "Test this config";

        public static string TtSavedConfigsCopy => IsPersian ? "کپی کانفیگ" : "Copy config";

        public static string TtSavedConfigsEditProfile => IsPersian ? "ویرایش پروفایل IKEv2" : "Edit the IKEv2 profile";

        public static string SavedConfigEditFailed => IsPersian ? "پروفایل ذخیره شده ویرایش نشد" : "The saved profile could not be updated";

        public static string TtSavedConfigsDelete => IsPersian ? "حذف از لیست ذخیره شده" : "Remove from the saved list";

        public static string TtSubscriptions => IsPersian
            ? "اشتراک های آنلاین و محلی را نگه دارید. هر اشتراک جداگانه ذخیره می شود، تا ده اشتراک پشتیبانی می شود و با حذف هر اشتراک همه کانفیگ های آن هم پاک می شوند."
            : "Keep online and local subscriptions. Each one is stored separately, up to ten are supported, and removing a subscription deletes every config it held.";

        public static string TtSubscriptionSelect => IsPersian ? "نمایش کانفیگ های این اشتراک" : "Show this subscription's configs";

        public static string TtSubscriptionRefresh => IsPersian ? "دریافت دوباره این لینک و جایگزینی کانفیگ ها" : "Fetch the link again and replace the configs";

        public static string TtSubscriptionDelete => IsPersian ? "حذف این اشتراک همراه با همه کانفیگ هایش" : "Remove this subscription and all of its configs";

        public static string TtSubscriptionPingAll => IsPersian ? "آزمایش همه کانفیگ های این اشتراک" : "Test every config in this subscription";

        public static string TtSubscriptionUdpPingAll => IsPersian ? "آزمایش UDP همه کانفیگ های این اشتراک" : "Test every config in this subscription over UDP";

        public static string TtSubscriptionPingCancel => IsPersian ? "لغو آزمایش پینگ در حال اجرا" : "Cancel the running ping test";

        public static string TtSubscriptionSaveConfig => IsPersian ? "این کانفیگ را در کانفیگ های ذخیره شده نگه دار" : "Save this config to SAVED CONFIGS";

        public static string TtSubscriptionAddToPool => IsPersian
            ? "هنگام هر اتصال، اول این اشتراک را دوباره می گیرد، کانفیگ هایش را آزمایش می کند و بعد به کش محلی و منابع معمولی می رود. اگر لینک در دسترس نباشد از کانفیگ های ذخیره شده استفاده می کند."
            : "On every connect, refresh this subscription first, test its configs, then move on to the local cache and the normal sources. If the link cannot be refreshed, its stored configs are used.";

        public static string TtCustomConfigs => IsPersian
            ? "کانفیگ های شخصی خود را برای اتصال مستقیم وارد کنید. اگر دو کانفیگ معتبر باشند، برنامه مستقیم با هر دو وصل می شود. اگر یک کانفیگ معتبر باشد، با همان یکی وصل می شود؛ برای این که برنامه یک کانفیگ تازه هم کنار آن بگیرد، در کادر دیگر گزینه «خودکار» را انتخاب کنید. کانفیگ های شخصی در صورت خرابی به صورت خودکار جایگزین نمی شوند."
            : "Enter your own proxy configs for direct connection. If both configs are valid, the app connects with them immediately. If one is valid, it connects with that one; pick AUTO in the other box to pair it with a freshly fetched config instead. Custom configs will not be replaced automatically if they fail a connection health check.";

        public static string TtCustomConfigsMore => IsPersian
            ? "گزینه های بیشتری برای کانفیگ های دلخواه در تب تنظیمات موجود است: آداپتور برای هر کانفیگ و موارد دیگر."
            : "More custom-config options are in the Settings tab: per-config adapters and more.";

        public static string MoreSettings => IsPersian ? "تنظیمات بیشتر" : "MORE SETTINGS";

        public static string TtDisableBackgroundChecks => IsPersian
            ? "بررسی پس زمینه به طور مداوم کانفیگ های جدید را آزمایش می کند و آنها را در استخر ذخیره می کند تا در صورت قطع اتصال جایگزین سریع تری در دسترس باشد. با فعال کردن این گزینه، استخر ذخیره بین جلسه ای به روز نمی شود."
            : "Background checks continuously test new configs and store them in a reserve pool for faster failover if a connection drops. Enabling this stops the between-session reserve pool from being updated.";

        public static string TtDisableRefreshTimer => IsPersian
            ? "هر ۱ ساعت یک بار، برنامه کانفیگ های جدید را دانلود کرده و در صورت نیاز آن ها را بدون قطع شدن اتصال شما به صورت یکپارچه جایگزین می کند. با فعال کردن این گزینه، این تعویض هوشمند بین جلسه ای غیرفعال می شود."
            : "Every 1 hour the app fetches updated configs and seamlessly swaps them in the background without dropping your connection. Enabling this stops the mid-session seamless swap.";

        public static string TtDisableAllAnimations => IsPersian
            ? "همه انیمیشن های برنامه را متوقف می کند، درخشش پس زمینه هم شامل آن می شود. با تغییر سوییچ ذخیره می شود."
            : "Stops the app's animations, the background glow included. The switch saves as soon as you flip it.";

        public static string DpiBypassTitle => IsPersian ? "دور زدن DPI" : "DPI BYPASS";

        public static string DpiBypassPresetLabel => IsPersian ? "پریست" : "PRESET";

        public static string TtDpiBypass => IsPersian
            ? "دست دادن TLS در همهٔ کانفیگ های TLS و REALITY، تونل های OpenVPN روی TCP و WARP روی MASQUE HTTP/2 در Aether تکه تکه می شود و پیش از هر دست دادن OpenVPN UDP، WireGuard و WARP روی MASQUE HTTP/3 یا WireGuard چند بسته پوشاننده ارسال می شود تا سامانهٔ DPI تونل را از بستهٔ اول نشناسد. این کار در کانفیگ های سفارشی اصلی، ذخیره شده، نود خروجی، برنامه ها و بازی ها و موتورهای WARP اعمال می شود و درایور لازم ندارد. ترفندهای مسیر TCP از پریست پیروی می کنند و بسته های پوشانندهٔ UDP همیشه یکسان هستند. بعد از تغییر، اتصال را دوباره برقرار کنید."
            : "Fragments the TLS handshake of every TLS / REALITY config, every OpenVPN-over-TCP tunnel and WARP over MASQUE HTTP/2 on Aether, and sends decoy datagrams before every OpenVPN UDP, WireGuard and WARP MASQUE HTTP/3 or WireGuard handshake so a DPI box never sees a recognisable first packet. It covers main, saved, exit-node and Apps & Games custom configs plus the WARP engines, needs no driver, and leaves traffic outside the app untouched. TCP splitting follows the preset while the UDP decoys stay the same. Reconnect after changing it.";

        public static string TtDpiBypassPreset => IsPersian
            ? "پریست سبک یک تکهٔ کوچک اول می فرستد و از sing-box می خواهد رکوردهای TLS را تقسیم کند؛ پریست متعادل علاوه بر آن در محل نام سرور هم تقسیم می کند و بین تکه ها کمی صبر می کند؛ پریست قوی تکه های بیشتر و تاخیر طولانی تری دارد و دو درخواست STUN Binding با ویژگی های ICE را در پایان بسته های پوشانندهٔ UDP قرار می دهد، برای فیلترهای سخت گیرتر. پریست TURN اتصال های UDP را از سرور TURN رد می کند و به سرور، نام کاربری و رمز نیاز دارد."
            : "LIGHT sends one small first segment and asks sing-box to split TLS records; BALANCED also splits at the server name and waits between the pieces; STRONG adds more fragments, a longer wait and ends the UDP decoy burst with two ICE STUN binding requests, for stricter filters. TURN relays UDP dials through a TURN server and needs a server, username and password.";

        public static string DpiBypassPresetName(string preset) => (preset ?? "").Trim().ToLowerInvariant() switch
        {
            "light"      => IsPersian ? "سبک"    : "Light",
            "strong"     => IsPersian ? "قوی"    : "Strong",
            "turn"       => "TURN",
            _            => IsPersian ? "متعادل" : "Balanced"
        };

        public static string DpiTurnServersLabel => IsPersian ? "سرورهای TURN" : "TURN SERVERS";

        public static string DpiTurnUsernameLabel => IsPersian ? "کاربر TURN" : "TURN USER";

        public static string DpiTurnPasswordLabel => IsPersian ? "رمز TURN" : "TURN PASS";

        public static string TtDpiTurn => IsPersian
            ? "آدرس سرورهای TURN با کاما یا خط جدید جدا می شوند (میزبان:پورت). ماسک TURN فقط برای اتصال های UDP به کار می رود و نام کاربری و رمز لازم است."
            : "TURN server addresses, separated by commas or new lines (host:port). The TURN mask only applies to UDP dials and needs a username and a password.";

        public static string BlockReplyLabel => IsPersian ? "مسدودسازی پاسخ (HTTP 403)" : "BLOCK REPLY (HTTP 403)";

        public static string TtBlockReply => IsPersian
            ? "وقتی روشن باشد، به اتصال مسدود شده پاسخ HTTP 403 داده می شود به جای اینکه بی صدا بسته شود. مسدودسازی UDP پاسخی نمی گیرد. بعد از تغییر، اتصال را دوباره برقرار کنید."
            : "When on, a blocked connection is answered with an HTTP 403 instead of being closed silently. UDP blocks never get a reply. Reconnect after changing it.";


        public static string OverlaySplitRegularTooltip => IsPersian ? "هدایت تمام ترافیک از طریق VPN، با رعایت قوانین تنظیم شده در این تب. این گزینه با انتخاب هر دو گزینه \"غیرفعال\" و \"اختصاصی\" در تب \"اسپلیت تانل\" فعال می شود." : "Route all traffic through the VPN, with respect to the rules set here. This option can be enabled with both \"DISABLED\" and \"EXCLUSIVE\" options in the \"Split Tunneling\" tab.";

        public static string OverlaySplitInclusiveTooltip => IsPersian ? "تنها برنامه های لیست شده در پایین از طریق پروکسی عبور داده می شوند." : "Only route the apps listed below through the proxy.";

        public static string MasterRulesTooltip => IsPersian ? "فعال یا غیرفعال کردن همه قوانین مسیریابی این تب." : "Enable or disable all the routing rules in this tab.";

        public static string TtOverlayStatsTitle   => IsPersian ? "ترافیک قوانین برنامه ها" : "APP RULE TRAFFIC";

        public static string TtOverlayStatsSession => IsPersian ? "نشست:" : "SESSION";

        public static string TtOverlayStatsTotal   => IsPersian ? "مجموع:" : "TOTAL";

        public static string TtOverlayStatsHint    => IsPersian ? "فقط ترافیک برنامه هایی که قانون فعال دارند محاسبه می شود." : "Only traffic of apps that have an enabled rule is counted.";

        public static string TtOverlayStatsProxy   => IsPersian ? "آمار زنده قوانین فقط در حالت VPN در دسترس است." : "Live rule stats are only available in VPN Mode.";

        public static string TtOverlayStatsNoRules => IsPersian ? "در حال حاضر هیچ قانون فعالی برای اندازه گیری وجود ندارد." : "There is no enabled rule to measure right now.";

        // ── Profiles ──

        public static string ProfilesWarpOnly => "WARP";

        public static string ProfilesWarpToProton => "WARP → PROTON";

        public static string ProfilesWarpToDefault => "WARP → DEFAULT";

        public static string ProfilesDefaultToProton => "DEFAULT → PROTON";

        public static string ProfilesProtonOnly => "PROTON";

        public static string ProfilesEntryNode => IsPersian ? "نود ورودی" : "ENTRY NODE";

        public static string ProfilesMiddleNode => IsPersian ? "نود میانی" : "MIDDLE NODE";

        public static string ProfilesExitNode => IsPersian ? "نود خروجی" : "EXIT NODE";

        public static string ProfilesPath => IsPersian ? "مسیر" : "PATH";

        public static string ProfilesLocation => IsPersian ? "مکان" : "LOC";

        public static string ProfilesEngine => IsPersian ? "موتور" : "ENGINE";

        public static string ProfilesConfig => IsPersian ? "کانفیگ" : "CONFIG";

        public static string ProfilesNone => IsPersian ? "هیچ کدام" : "NONE";

        public static string ProfilesPathDefault => IsPersian ? "پیش فرض" : "DEFAULT";

        public static string ProfilesPathWarp => "WARP";

        public static string ProfilesPathCustom => IsPersian ? "سفارشی" : "CUSTOM";

        public static string ProfilesPathProton => IsPersian ? "پروتون" : "PROTON";

        public static string ProfilesEngineUsque => "USQUE";

        public static string ProfilesEngineAether => "AETHER";

        public static string ProfilesLocationAll => IsPersian ? "همه" : "ALL";

        public static string ProfilesLocationRandom => IsPersian ? "تصادفی" : "RANDOM";

        public static string ProfilesLocationAuto => IsPersian ? "خودکار" : "AUTO";

        public static string ProfilesDefaultName => IsPersian ? "پروفایل" : "Profile";

        public static string ProfilesColorTooltip => IsPersian ? "تغییر رنگ پروفایل" : "Change the profile color";

        public static string ProfilesEnableTip => IsPersian ? "فعال کردن پروفایل" : "Enable this profile";

        public static string ProfilesDisableTip => IsPersian ? "غیرفعال کردن پروفایل" : "Disable this profile";

        public static string ProfilesConfigPlaceholder => "vless:// / wireguard:// / .ovpn / sing-box JSON";

        public static string ToastProfileApplied(string name, bool reconnect)
            => (IsPersian ? $"پروفایل «{name}» فعال شد." : $"Profile '{name}' is on.")
             + (reconnect ? " " + ToastReconnectChanges : "");

        public static string ToastProfileDisabled(bool reconnect)
            => (IsPersian ? "پروفایل غیرفعال شد." : "The profile is off.")
             + (reconnect ? " " + ToastReconnectChanges : "");

        public static string ToastProfileDropped => IsPersian
            ? "یکی از تنظیماتی که پروفایل تغییر داده بود دستی عوض شد و پروفایل غیرفعال شد."
            : "A setting the profile changed was edited, so the profile was turned off.";

        public static string ToastProfileApplyFailed => IsPersian ? "اعمال پروفایل ممکن نشد." : "The profile could not be applied.";

        public static string ToastProfileProtonSetupRequired => IsPersian
            ? "ابتدا پروفایل مهمان پروتون را در تنظیمات > تنظیمات پیشرفته > PROTON EXIT راه اندازی کنید و مکان ها را دریافت کنید."
            : "Set up the Proton guest profile and fetch its locations in Settings > Advanced Settings > PROTON EXIT first.";

        public static string ToastProfileProtonLocationMissing(string name) => IsPersian
            ? $"پروتون در حال حاضر مکانی به نام {name} ندارد."
            : $"Proton has no location named {name} right now.";

        public static string ToastProfileProtonEntryFailed(string reason) => IsPersian
            ? $"نود ورودی پروتون آماده نشد: {reason}"
            : $"The Proton entry could not be prepared: {reason}";

        public static string ToastProfileExitLocationMissing(string name) => IsPersian
            ? $"مکان خروجی {name} در حال حاضر در دسترس نیست."
            : $"The exit location {name} is not available right now.";

        public static string ToastProfileNameRequired => IsPersian ? "یک نام برای پروفایل وارد کنید." : "Enter a profile name.";
}
}
