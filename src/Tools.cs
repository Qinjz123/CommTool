using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace CommTool
{
    public class ToolDef
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Group { get; set; }
        public string Desc { get; set; }
        public Func<FrameworkElement> Make { get; set; }
    }

    static class Tools
    {
        /// <summary>
        /// 界面版本（如 v1.0.1），由 AssemblyInfo.cs 中的 AssemblyVersion 派生，
        /// 标题栏、关于、首页统一从这里取，改版本只需改 AssemblyInfo.cs 一处。
        /// </summary>
        public static string Ver
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return "v" + v.Major + "." + v.Minor + "." + Math.Max(v.Build, 0);
            }
        }

        public const string Author = "Qinjz";

        public static readonly List<ToolDef> All = new List<ToolDef>
        {
            new ToolDef { Id="comm",  Name="串口调试工具", Group="通讯调试", Desc="串口收发 · 快捷指令 · 轮询发送",
                          Make = () => new CommPage() },
            new ToolDef { Id="net",   Name="网口调试工具", Group="通讯调试", Desc="TCP 服务端 / 客户端 / UDP",
                          Make = () => new NetPage() },
            new ToolDef { Id="netdiag", Name="网络诊断",   Group="通讯调试", Desc="ping / 端口连通 / 端口占用 / 本机网络 / 路由追踪 / DNS / ARP / 路由表",
                          Make = () => new NetDiagPage() },
            new ToolDef { Id="ftp",   Name="FTP 工具",    Group="通讯调试", Desc="FTP / FTPS · 目录浏览与传输 · 原始命令调试 · 按需定时拉取 / 上传",
                          Make = () => new FtpPage() },
            new ToolDef { Id="text",  Name="文本工具",     Group="数据处理", Desc="编码 / 进制 / Base64 / 图片 PDF 互转",
                          Make = () => new TextPage() },
            new ToolDef { Id="db",    Name="数据库工具",   Group="数据处理", Desc="Access / SqlServer / SQLite\nMySQL / Oracle / PostgreSQL",
                          Make = () => new DbPage() },
            new ToolDef { Id="excel", Name="EXCEL 工具",   Group="数据处理", Desc="读取 xlsx / csv 按工作表预览",
                          Make = () => new ExcelPage() },
            new ToolDef { Id="search",Name="文件内容搜索", Group="辅助工具", Desc="按目录 + 后缀 + 内容关键字搜索",
                          Make = () => new SearchPage() },
            new ToolDef { Id="files", Name="文件搜索",     Group="辅助工具", Desc="类似 Everything 的文件名搜索",
                          Make = () => new FilesPage() },
            new ToolDef { Id="json",  Name="JSON 工具",    Group="辅助工具", Desc="校验 / 定位错误行列 / 格式化 / 树形查看 / 生成实体",
                          Make = () => new JsonPage() },
            new ToolDef { Id="xml",   Name="XML 工具",     Group="辅助工具", Desc="校验 / 定位错误行列 / 格式化 / 树形查看 / 生成实体",
                          Make = () => new XmlPage() },
            new ToolDef { Id="time",  Name="时间戳工具",   Group="辅助工具", Desc="当前时间 / 时区 / 本机 IP · 时间戳与时间互转",
                          Make = () => new TimestampPage() },
            new ToolDef { Id="http",  Name="HTTP 工具",    Group="辅助工具", Desc="发送请求 / 查看响应与响应头 / 历史记录",
                          Make = () => new HttpPage() },
            new ToolDef { Id="ws",    Name="WebService 调试", Group="辅助工具", Desc="解析 WSDL / 列方法 / 填参数发 SOAP / 看响应",
                          Make = () => new WsPage() },
            new ToolDef { Id="ocr",   Name="图片转文字",   Group="辅助工具", Desc="粘贴截图 / 拖入图片 / 系统 OCR 识别 / 结果可直接复制",
                          Make = () => new OcrPage() },
            new ToolDef { Id="img",   Name="图片工具",     Group="辅助工具", Desc="格式转换 PNG / JPG / BMP / GIF / TIFF / ICO · 批量 · 缩放 · 旋转 · 水印",
                          Make = () => new ImagePage() },
            new ToolDef { Id="pdf",   Name="PDF 工具",     Group="辅助工具", Desc="合并 / 拆分提取页 / 转图片 / 图片转 PDF / 页面旋转",
                          Make = () => new PdfPage() },
        };

        public static ToolDef Get(string id)
        {
            foreach (var t in All) if (t.Id == id) return t;
            return null;
        }
    }
}
