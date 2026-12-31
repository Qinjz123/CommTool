using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace CommTool
{
    public class CommCfg
    {
        public string Port { get; set; }
        public int Baud { get; set; }
        public string Parity { get; set; }
        public int DataBits { get; set; }
        public string StopBits { get; set; }
        public string Protocol { get; set; }
        public string Charset { get; set; }
        public int SendTimeout { get; set; }
        public int ReadTimeout { get; set; }
        public bool DtrEnable { get; set; }
        public bool DiscardNull { get; set; }
        public bool RtsEnable { get; set; }
        public bool AutoEnumPort { get; set; }
        public string SendText { get; set; }

        public CommCfg()
        {
            Port = "COM1"; Baud = 9600; Parity = "无"; DataBits = 8; StopBits = "1";
            Protocol = "None"; Charset = "Default"; SendTimeout = 1000; ReadTimeout = 3000;
            DtrEnable = true; DiscardNull = false; RtsEnable = false; AutoEnumPort = true;
            SendText = @"|PH|\^|20251023AAA001||||||||||";
        }
    }

    public class NetCfg
    {
        public string Type { get; set; }
        public string Ip { get; set; }
        public int Port { get; set; }
        public string Charset { get; set; }
        public int Timeout { get; set; }
        public bool KeepAlive { get; set; }
        public bool AutoReconnect { get; set; }
        public string SendText { get; set; }

        public NetCfg()
        {
            Type = "TCP 服务端"; Ip = "127.0.0.1"; Port = 2012;
            Charset = "Default"; Timeout = 3000; KeepAlive = true; AutoReconnect = false;
            SendText = @"|PH|\^|20251023AAA001||||||||||";
        }
    }

    /// <summary>
    /// 数据库连接配置，字段与主程序 LingYun.Interface.Labcom 的 DataBaseEntity 一一对应，
    /// 这样弹窗里的参数项、连接串拼装、验证 SQL 都能和主程序保持同一套口径。
    /// </summary>
    public class DbCfg
    {
        /// <summary>Access / SqlServer / SQLite / MySql / Oracle / Access2007 / PostgreSQL</summary>
        public string Type { get; set; }
        /// <summary>数据库文件路径（Access / Access2007 / SQLite）</summary>
        public string Path { get; set; }
        /// <summary>数据库名；Oracle 下是服务名</summary>
        public string DbName { get; set; }
        /// <summary>IP（可填 .\电脑名称）</summary>
        public string Ip { get; set; }
        /// <summary>端口，留空时用各库默认值</summary>
        public string Port { get; set; }
        public string User { get; set; }
        public string Pwd { get; set; }
        /// <summary>PostgreSQL 的 schema；Access 下可直接填整条 ODBC 连接串</summary>
        public string SearchPath { get; set; }
        /// <summary>测试连接时执行的 SQL，留空走各库默认那句</summary>
        public string CheckSql { get; set; }
        public int ConnTimeout { get; set; }
        public int CmdTimeout { get; set; }
        public string Sql { get; set; }

        public DbCfg()
        {
            Type = "Access"; Path = ""; DbName = "lis"; Ip = "127.0.0.1"; Port = "";
            User = "sa"; Pwd = ""; SearchPath = ""; CheckSql = "";
            ConnTimeout = 15; CmdTimeout = 30;
            Sql = "select * from result where sampleid = '12345'";
        }

        public DbCfg Clone()
        {
            return (DbCfg)MemberwiseClone();
        }
    }

    public class DirItem
    {
        public string Path { get; set; }
        public bool On { get; set; }
        public DirItem() { Path = ""; On = true; }
        public DirItem(string p, bool on) { Path = p; On = on; }
    }

    public class FilesCfg
    {
        public string Scope { get; set; }
        public List<DirItem> Dirs { get; set; }
        public bool SubDir { get; set; }
        public bool SkipSystem { get; set; }
        public string Keyword { get; set; }
        /// <summary>搜索结果只显示文件夹</summary>
        public bool OnlyDir { get; set; }
        /// <summary>搜索结果只显示文件</summary>
        public bool OnlyFile { get; set; }
        /// <summary>启用「按后缀隐藏文件」</summary>
        public bool HideExtOn { get; set; }
        /// <summary>仅显示文件的后缀（白名单），空表示不限，逗号/分号分隔，如 .txt,.csv,.xml</summary>
        public string OnlyExt { get; set; }
        /// <summary>不显示的文件后缀（黑名单），逗号/分号分隔，如 .dll,.pdb,.config</summary>
        public string HideExt { get; set; }
        /// <summary>用户是否在设置里显式选过搜索范围；false 时若已配勾选目录则自动按「仅指定目录」生效</summary>
        public bool ScopeExplicit { get; set; }

        public FilesCfg()
        {
            Scope = "all"; SubDir = true; SkipSystem = true; Keyword = "";
            OnlyDir = false; OnlyFile = false; HideExtOn = false;
            OnlyExt = ""; HideExt = ""; ScopeExplicit = false;
            Dirs = new List<DirItem>();
        }
    }

    public class TextCfg
    {
        public string Content { get; set; }
        public TextCfg() { Content = ""; }
    }

    public class JsonCfg
    {
        /// <summary>上次编辑的 JSON 文本（太长就不存，避免注册表项过大）</summary>
        public string Text { get; set; }
        /// <summary>缩进：2 / 4 / 1(制表符)</summary>
        public int Indent { get; set; }
        /// <summary>生成实体的目标语言：C# / Java（默认 C#）</summary>
        public string EntityLang { get; set; }
        public JsonCfg() { Text = ""; Indent = 2; EntityLang = "C#"; }
    }

    public class XmlCfg
    {
        /// <summary>上次编辑的 XML 文本（太长就不存，避免注册表项过大）</summary>
        public string Text { get; set; }
        /// <summary>缩进：2 / 4 / 1(制表符)</summary>
        public int Indent { get; set; }
        /// <summary>生成实体的目标语言：C# / Java（默认 C#）</summary>
        public string EntityLang { get; set; }
        public XmlCfg() { Text = ""; Indent = 2; EntityLang = "C#"; }
    }

    /// <summary>一条 HTTP 请求历史</summary>
    public class HttpItem
    {
        public string Method { get; set; }
        public string Url { get; set; }
        public string Headers { get; set; }
        public string Body { get; set; }
        public string Time { get; set; }
        /// <summary>下面是新版结构化字段；老历史里这些为 null，回填时退化成 Headers/Body 文本</summary>
        public List<HttpHdr> HeaderRows { get; set; }
        public List<HttpForm> FormRows { get; set; }
        public List<HttpForm> UrlRows { get; set; }
        public string BodyMode { get; set; }
        public string RawLang { get; set; }
        public string BinaryPath { get; set; }
        public string GqlQuery { get; set; }
        public string GqlVars { get; set; }
        public HttpItem()
        {
            Method = "POST"; Url = ""; Headers = ""; Body = ""; Time = "";
            HeaderRows = new List<HttpHdr>(); FormRows = new List<HttpForm>(); UrlRows = new List<HttpForm>();
            BodyMode = "raw"; RawLang = "自动"; BinaryPath = ""; GqlQuery = ""; GqlVars = "";
        }
    }

    /// <summary>参数表里的一行（勾选后才拼进 URL）</summary>
    public class HttpParam
    {
        public string Key { get; set; }
        public string Value { get; set; }
        public bool On { get; set; }
        public HttpParam() { Key = ""; Value = ""; On = true; }
    }

    /// <summary>请求头表格里的一行（勾选后才发送）</summary>
    public class HttpHdr
    {
        public string Key { get; set; }
        public string Value { get; set; }
        /// <summary>仅备注，不发送</summary>
        public string Desc { get; set; }
        public bool On { get; set; }
        public HttpHdr() { Key = ""; Value = ""; Desc = ""; On = true; }
    }

    /// <summary>form-data / x-www-form-urlencoded 表格里的一行</summary>
    public class HttpForm
    {
        public string Key { get; set; }
        /// <summary>文本值，或 Type=File 时的文件路径</summary>
        public string Value { get; set; }
        /// <summary>Text / File</summary>
        public string Type { get; set; }
        public string Desc { get; set; }
        public bool On { get; set; }
        public HttpForm() { Key = ""; Value = ""; Type = "Text"; Desc = ""; On = true; }
    }

    public class HttpCfg
    {
        /// <summary>上次用的方法和 URL</summary>
        public string Method { get; set; }
        public string Url { get; set; }
        /// <summary>请求头（每行一个 Name: Value）</summary>
        public string Headers { get; set; }
        /// <summary>请求体（太长就不存，避免注册表项过大）</summary>
        public string Body { get; set; }
        /// <summary>参数表（拼到 URL）</summary>
        public List<HttpParam> Params { get; set; }
        /// <summary>请求头表格；为空时从旧 Headers 文本迁移</summary>
        public List<HttpHdr> HeaderRows { get; set; }
        /// <summary>body 模式：none / form-data / x-www-form-urlencoded / raw / binary / GraphQL</summary>
        public string BodyMode { get; set; }
        /// <summary>raw 模式的内容类型：自动 / Text / JSON / XML / JavaScript / HTML</summary>
        public string RawLang { get; set; }
        /// <summary>form-data 与 x-www-form-urlencoded 共用的行（各自一份，按模式显示）</summary>
        public List<HttpForm> FormRows { get; set; }
        /// <summary>x-www-form-urlencoded 单独存一份，切模式互不覆盖</summary>
        public List<HttpForm> UrlRows { get; set; }
        /// <summary>binary 模式选中的文件路径</summary>
        public string BinaryPath { get; set; }
        /// <summary>GraphQL 查询串</summary>
        public string GqlQuery { get; set; }
        /// <summary>GraphQL 变量 JSON 文本</summary>
        public string GqlVars { get; set; }
        /// <summary>超时（秒）</summary>
        public int Timeout { get; set; }
        /// <summary>请求历史，最新在前，最多 20 条</summary>
        public List<HttpItem> History { get; set; }

        public HttpCfg()
        {
            Method = "POST"; Url = "";
            Headers = "Content-Type: text/xml;charset=utf-8";
            Body = ""; Timeout = 30;
            Params = new List<HttpParam>();
            HeaderRows = new List<HttpHdr>();
            BodyMode = "raw"; RawLang = "自动";
            FormRows = new List<HttpForm>(); UrlRows = new List<HttpForm>();
            BinaryPath = ""; GqlQuery = ""; GqlVars = "";
            History = new List<HttpItem>();
        }
    }

    public class WsCfg
    {
        /// <summary>上次解析的 WSDL 地址</summary>
        public string Url { get; set; }
        /// <summary>SOAP 版本：自动 / SOAP 1.1 / SOAP 1.2</summary>
        public string SoapVer { get; set; }
        /// <summary>上次选中的方法名</summary>
        public string Method { get; set; }
        /// <summary>额外请求头（每行一个 Name: Value）</summary>
        public string Headers { get; set; }
        /// <summary>上次手写的 SOAP 信封（太长就不存，避免注册表项过大）</summary>
        public string Soap { get; set; }
        /// <summary>超时（秒）</summary>
        public int Timeout { get; set; }
        /// <summary>参数值记忆：键形如 "方法名|参数名" → 值</summary>
        public Dictionary<string, string> ParamValues { get; set; }

        public WsCfg()
        {
            Url = ""; SoapVer = "SOAP 1.1"; Method = ""; Headers = ""; Soap = "";
            Timeout = 30;
            ParamValues = new Dictionary<string, string>();
        }
    }

    public class OcrCfg
    {
        /// <summary>识别语言 tag，空表示让系统按用户语言自动挑</summary>
        public string Lang { get; set; }
        /// <summary>整理方式：line 按行 / para 整段 / trim 去空行</summary>
        public string Mode { get; set; }
        /// <summary>汉字之间的空格自动删掉</summary>
        public bool MergeCjk { get; set; }
        /// <summary>全角数字/字母转半角</summary>
        public bool HalfWidth { get; set; }
        /// <summary>结果用等宽字体</summary>
        public bool Mono { get; set; }

        public OcrCfg()
        {
            Lang = ""; Mode = "line";
            MergeCjk = true; HalfWidth = true; Mono = true;
        }
    }

    public class ImgCfg
    {
        /// <summary>输出目录，空表示用默认的「图片\converted」</summary>
        public string OutDir { get; set; }
        /// <summary>上次选的目标格式：PNG / JPG / BMP / GIF / TIFF / ICO</summary>
        public string Fmt { get; set; }
        /// <summary>JPG 质量 30-100</summary>
        public int Quality { get; set; }
        /// <summary>水印文字</summary>
        public string WmText { get; set; }

        public ImgCfg()
        {
            OutDir = ""; Fmt = "PNG"; Quality = 85; WmText = "内部资料";
        }
    }

    public class PdfCfg
    {
        /// <summary>上次的模式：merge / split / toimg / img2pdf / rotate</summary>
        public string Mode { get; set; }
        /// <summary>输出目录，空表示用默认的「文档\pdf_out」</summary>
        public string OutDir { get; set; }
        /// <summary>转图片格式：PNG / JPG</summary>
        public string ImgFmt { get; set; }
        /// <summary>转图片 DPI：72 / 150 / 200 / 300</summary>
        public int Dpi { get; set; }
        /// <summary>JPG 质量 60-100</summary>
        public int Quality { get; set; }

        public PdfCfg()
        {
            Mode = "merge"; OutDir = ""; ImgFmt = "PNG"; Dpi = 150; Quality = 85;
        }
    }

    /// <summary>FTP 定时拉取 / 定时上传其中一组配置。</summary>
    public class FtpTaskCfg
    {
        /// <summary>单任务启用开关；定时面板收起时强制为 false</summary>
        public bool Enabled { get; set; }
        /// <summary>轮询间隔（秒），最小 1</summary>
        public int Interval { get; set; }
        /// <summary>文件名通配符，如 *.xml</summary>
        public string Pattern { get; set; }
        /// <summary>FTP 端目录（相对当前目录或绝对路径）</summary>
        public string FtpDir { get; set; }
        /// <summary>本地目录</summary>
        public string LocalDir { get; set; }
        /// <summary>上传成功后是否删除本地文件（仅定时上传用）</summary>
        public bool DeleteLocalAfter { get; set; }

        /// <summary>JavaScriptSerializer 反序列化要求无参构造；缺它会让整份 Settings 加载失败。</summary>
        public FtpTaskCfg() : this(true) { }

        public FtpTaskCfg(bool pull)
        {
            Enabled = false;
            Interval = 60;
            Pattern = "*.xml";
            FtpDir = pull ? "upload" : "download";
            LocalDir = pull ? @"D:\FtpTool\Result" : @"D:\FtpTool\Upload";
            DeleteLocalAfter = !pull;
        }
    }

    /// <summary>一条 FTP 历史连接</summary>
    public class FtpHistItem
    {
        public string Host { get; set; }
        public string Port { get; set; }
        public string User { get; set; }
        public string Proto { get; set; }
        public string Passive { get; set; }
        public string Encoding { get; set; }
        public string Path { get; set; }
        public FtpHistItem() { Host = ""; Port = "21"; User = ""; Proto = "FTP"; Passive = "被动 PASV（推荐）"; Encoding = "UTF-8"; Path = "/"; }
    }

    public class FtpCfg
    {
        public string Host { get; set; }
        public string Port { get; set; }
        public string User { get; set; }
        public string Password { get; set; }
        /// <summary>FTP / FTPS（显式 AUTH TLS）</summary>
        public string Proto { get; set; }
        /// <summary>被动 PASV（推荐） / 主动 PORT</summary>
        public string Passive { get; set; }
        /// <summary>UTF-8 / GBK / ASCII</summary>
        public string Encoding { get; set; }
        public int Timeout { get; set; }
        /// <summary>默认本地下载目录</summary>
        public string LocalDir { get; set; }
        /// <summary>被动地址覆盖：服务器 227 回内网 IP 时手填可达地址</summary>
        public string PasvIp { get; set; }
        /// <summary>传输类型 I / A</summary>
        public string TransMode { get; set; }
        /// <summary>上次浏览的 FTP 路径</summary>
        public string Path { get; set; }
        /// <summary>顶栏「定时任务」面板是否展开；默认 false，现场不用时不显示</summary>
        public bool ShowSched { get; set; }
        public FtpTaskCfg Pull { get; set; }
        public FtpTaskCfg Push { get; set; }
        public List<FtpHistItem> History { get; set; }

        public FtpCfg()
        {
            Host = "192.168.1.100"; Port = "21"; User = "labcom"; Password = "";
            Proto = "FTP"; Passive = "被动 PASV（推荐）"; Encoding = "UTF-8"; Timeout = 10;
            LocalDir = @"D:\FtpTool\Result"; PasvIp = ""; TransMode = "I"; Path = "/";
            ShowSched = false;
            Pull = new FtpTaskCfg(true);
            Push = new FtpTaskCfg(false);
            History = new List<FtpHistItem>();
        }
    }

    public class Settings
    {
        public bool Dark { get; set; }
        /// <summary>点关闭时进托盘（true）还是直接退出（false）</summary>
        public bool CloseToTray { get; set; }
        /// <summary>允许开多个窗口（默认 false：第二次启动只把已有窗口叫回前台）</summary>
        public bool AllowMulti { get; set; }
        /// <summary>全局「显示 / 隐藏」快捷键，空表示不用；写法如 Ctrl+Alt+C</summary>
        public string Hotkey { get; set; }
        /// <summary>启动时自动检查更新</summary>
        public bool AutoCheckUpdate { get; set; }
        /// <summary>自动检查时忽略的版本标签（点「忽略此版本」后写入）</summary>
        public string SkipVersion { get; set; }
        public CommCfg Comm { get; set; }
        public NetCfg Net { get; set; }
        public DbCfg Db { get; set; }
        public FilesCfg Files { get; set; }
        public TextCfg Text { get; set; }
        public JsonCfg Json { get; set; }
        public XmlCfg Xml { get; set; }
        public HttpCfg Http { get; set; }
        public WsCfg Ws { get; set; }
        public OcrCfg Ocr { get; set; }
        public ImgCfg Img { get; set; }
        public PdfCfg Pdf { get; set; }
        public FtpCfg Ftp { get; set; }
        /// <summary>界面记忆：表格列宽、排序列等（键形如 files.w.0 / files.sort）</summary>
        public Dictionary<string, string> Ui { get; set; }

        public Settings()
        {
            Dark = true;
            CloseToTray = false;
            Hotkey = "Ctrl+Alt+C";
            AutoCheckUpdate = true;
            SkipVersion = "";
            Comm = new CommCfg();
            Net = new NetCfg();
            Db = new DbCfg();
            Files = new FilesCfg();
            Text = new TextCfg();
            Json = new JsonCfg();
            Xml = new XmlCfg();
            Http = new HttpCfg();
            Ws = new WsCfg();
            Ocr = new OcrCfg();
            Img = new ImgCfg();
            Pdf = new PdfCfg();
            Ftp = new FtpCfg();
            Ui = new Dictionary<string, string>();
        }
    }

    /// <summary>配置存 HKCU\Software\CommTool，不落地任何文件，保持单 exe。</summary>
    static class Cfg
    {
        const string RegPath = @"Software\CommTool";
        const string BakValue = "settings_prev";
        const string BadValue = "settings_bad";
        public static Settings S = new Settings();

        public static void Load()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k == null) return;
                    var raw = k.GetValue("settings") as string;
                    if (string.IsNullOrEmpty(raw)) return;
                    Settings s;
                    try { s = new JavaScriptSerializer().Deserialize<Settings>(raw); }
                    catch
                    {
                        // 反序列化失败时绝不静默丢失现场配置：原串留证到 settings_bad，并保留一份可恢复备份
                        try
                        {
                            using (var w = Registry.CurrentUser.CreateSubKey(RegPath))
                            {
                                w.SetValue(BadValue, raw);
                                if (w.GetValue(BakValue) == null) w.SetValue(BakValue, raw);
                            }
                        }
                        catch { }
                        return;
                    }
                    if (s != null)
                    {
                        // 老配置里没有 AutoCheckUpdate 字段：缺键时按默认开启，显式存过 false 的保持关闭
                        if (raw.IndexOf("\"AutoCheckUpdate\"", StringComparison.Ordinal) < 0) s.AutoCheckUpdate = true;
                        if (s.SkipVersion == null) s.SkipVersion = "";
                        if (s.Comm == null) s.Comm = new CommCfg();
                        if (s.Net == null) s.Net = new NetCfg();
                        if (s.Db == null) s.Db = new DbCfg();
                        if (s.Files == null) s.Files = new FilesCfg();
                        if (s.Files.Dirs == null) s.Files.Dirs = new List<DirItem>();
                        if (s.Files.OnlyExt == null) s.Files.OnlyExt = "";
                        if (s.Files.HideExt == null) s.Files.HideExt = "";
                        if (s.Files.OnlyDir && s.Files.OnlyFile) s.Files.OnlyDir = false;
                        // 配了勾选的固定目录但没显式选过范围时，自动按「仅指定目录」生效，避免目录白配
                        if (!s.Files.ScopeExplicit && s.Files.Scope == "all" && HasCheckedDir(s.Files)) s.Files.Scope = "dirs";
                        if (s.Text == null) s.Text = new TextCfg();
                        if (s.Json == null) s.Json = new JsonCfg();
                        if (string.IsNullOrEmpty(s.Json.EntityLang)) s.Json.EntityLang = "C#";
                        if (s.Xml == null) s.Xml = new XmlCfg();
                        if (string.IsNullOrEmpty(s.Xml.EntityLang)) s.Xml.EntityLang = "C#";
                        if (s.Http == null) s.Http = new HttpCfg();
                        if (s.Http.History == null) s.Http.History = new List<HttpItem>();
                        if (s.Http.Params == null) s.Http.Params = new List<HttpParam>();
                        if (s.Http.HeaderRows == null) s.Http.HeaderRows = new List<HttpHdr>();
                        if (s.Http.FormRows == null) s.Http.FormRows = new List<HttpForm>();
                        if (s.Http.UrlRows == null) s.Http.UrlRows = new List<HttpForm>();
                        if (string.IsNullOrEmpty(s.Http.BodyMode)) s.Http.BodyMode = "raw";
                        if (string.IsNullOrEmpty(s.Http.RawLang)) s.Http.RawLang = "自动";
                        if (s.Http.BinaryPath == null) s.Http.BinaryPath = "";
                        if (s.Http.GqlQuery == null) s.Http.GqlQuery = "";
                        if (s.Http.GqlVars == null) s.Http.GqlVars = "";
                        foreach (var it in s.Http.History)
                        {
                            if (it.HeaderRows == null) it.HeaderRows = new List<HttpHdr>();
                            if (it.FormRows == null) it.FormRows = new List<HttpForm>();
                            if (it.UrlRows == null) it.UrlRows = new List<HttpForm>();
                            if (string.IsNullOrEmpty(it.BodyMode)) it.BodyMode = "raw";
                            if (string.IsNullOrEmpty(it.RawLang)) it.RawLang = "自动";
                        }
                        if (s.Http.Timeout <= 0) s.Http.Timeout = 30;
                        if (s.Ws == null) s.Ws = new WsCfg();
                        if (s.Ws.ParamValues == null) s.Ws.ParamValues = new Dictionary<string, string>();
                        if (s.Ws.Timeout <= 0) s.Ws.Timeout = 30;
                        if (string.IsNullOrEmpty(s.Ws.SoapVer)) s.Ws.SoapVer = "SOAP 1.1";
                        if (s.Ocr == null) s.Ocr = new OcrCfg();
                        if (string.IsNullOrEmpty(s.Ocr.Mode)) s.Ocr.Mode = "line";
                        if (s.Img == null) s.Img = new ImgCfg();
                        if (string.IsNullOrEmpty(s.Img.Fmt)) s.Img.Fmt = "PNG";
                        if (s.Img.Quality < 30 || s.Img.Quality > 100) s.Img.Quality = 85;
                        if (s.Img.WmText == null) s.Img.WmText = "内部资料";
                        if (s.Pdf == null) s.Pdf = new PdfCfg();
                        if (string.IsNullOrEmpty(s.Pdf.Mode)) s.Pdf.Mode = "merge";
                        if (string.IsNullOrEmpty(s.Pdf.ImgFmt)) s.Pdf.ImgFmt = "PNG";
                        if (s.Pdf.Dpi != 72 && s.Pdf.Dpi != 150 && s.Pdf.Dpi != 200 && s.Pdf.Dpi != 300) s.Pdf.Dpi = 150;
                        if (s.Pdf.Quality < 60 || s.Pdf.Quality > 100) s.Pdf.Quality = 85;
                        if (s.Pdf.OutDir == null) s.Pdf.OutDir = "";
                        if (s.Ftp == null) s.Ftp = new FtpCfg();
                        if (s.Ftp.Pull == null) s.Ftp.Pull = new FtpTaskCfg(true);
                        if (s.Ftp.Push == null) s.Ftp.Push = new FtpTaskCfg(false);
                        if (s.Ftp.History == null) s.Ftp.History = new List<FtpHistItem>();
                        if (s.Ftp.Pull.Interval < 1) s.Ftp.Pull.Interval = 60;
                        if (s.Ftp.Push.Interval < 1) s.Ftp.Push.Interval = 60;
                        if (s.Ftp.Timeout < 1) s.Ftp.Timeout = 10;
                        if (s.Ftp.Password == null) s.Ftp.Password = "";
                        if (s.Ftp.PasvIp == null) s.Ftp.PasvIp = "";
                        if (string.IsNullOrEmpty(s.Ftp.TransMode)) s.Ftp.TransMode = "I";
                        if (string.IsNullOrEmpty(s.Ftp.Path)) s.Ftp.Path = "/";
                        if (s.Ftp.LocalDir == null) s.Ftp.LocalDir = @"D:\FtpTool\Result";
                        // 面板收起时不允许残留启用态，杜绝「界面没显示但后台还在传」
                        if (!s.Ftp.ShowSched) { s.Ftp.Pull.Enabled = false; s.Ftp.Push.Enabled = false; }
                        if (s.Ui == null) s.Ui = new Dictionary<string, string>();
                        S = s;
                    }
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                string json = new JavaScriptSerializer().Serialize(S);
                using (var k = Registry.CurrentUser.CreateSubKey(RegPath))
                {
                    var old = k.GetValue("settings") as string;
                    if (old == json) return;
                    // 每次覆盖前留一份上一次有效配置，误点「恢复默认」或改制不兼容时都能找回
                    if (!string.IsNullOrEmpty(old)) k.SetValue(BakValue, old);
                    k.SetValue("settings", json);
                }
            }
            catch { }
        }

        /// <summary>从 settings_prev 恢复上一次配置；返回是否成功。</summary>
        public static bool RestorePrev()
        {
            try
            {
                string prev;
                using (var k = Registry.CurrentUser.OpenSubKey(RegPath))
                    prev = k == null ? null : k.GetValue(BakValue) as string;
                if (string.IsNullOrEmpty(prev)) return false;
                var s = new JavaScriptSerializer().Deserialize<Settings>(prev);
                if (s == null) return false;
                S = s;
                Save();
                return true;
            }
            catch { return false; }
        }

        public static void Reset()
        {
            S = new Settings();
            Save();
        }

        static bool HasCheckedDir(FilesCfg f)
        {
            if (f == null || f.Dirs == null) return false;
            foreach (var d in f.Dirs)
                if (d.On && !string.IsNullOrWhiteSpace(d.Path)) return true;
            return false;
        }

        public static string DefaultDir()
        {
            try { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), ""); }
            catch { return ""; }
        }
    }
}
