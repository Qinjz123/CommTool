# CommTool · 通讯调试工具箱

面向通讯联调与现场排障的 Windows 桌面工具集。17 个常用工具集成在单个可执行文件中，无需安装、不写配置文件，深色 / 浅色主题、窗口位置与各工具参数自动记忆。

- 技术栈：C# / WPF / .NET Framework 4.5（Windows 系统自带，无需额外安装运行时）
- 当前版本：`v1.0.1`
- 作者：Qinjz
- 仓库：<https://github.com/Qinjz123/CommTool>

## 功能一览

| 分组 | 工具 | 说明 |
| --- | --- | --- |
| 通讯调试 | 串口调试工具 | 串口收发、快捷指令、轮询发送、收发日志 |
| 通讯调试 | 网口调试工具 | TCP 服务端 / 客户端、UDP |
| 通讯调试 | 网络诊断 | ping、端口连通、端口占用、本机网络、路由追踪、DNS、ARP、路由表、HTTP.SYS 占用 |
| 通讯调试 | FTP 工具 | FTP / FTPS、目录浏览与传输、原始命令调试、按需定时拉取 / 上传 |
| 数据处理 | 文本工具 | 编码转换、进制转换、Base64、图片 / PDF 互转 |
| 数据处理 | 数据库工具 | Access / SQL Server / SQLite / MySQL / Oracle / PostgreSQL / Access 2007 连接测试与查询 |
| 数据处理 | Excel 工具 | 读取 xlsx / csv，按工作表预览 |
| 辅助工具 | 文件内容搜索 | 按目录 + 后缀 + 内容关键字搜索 |
| 辅助工具 | 文件搜索 | 类似 Everything 的文件名即时搜索 |
| 辅助工具 | JSON 工具 | 校验并定位错误行列、格式化、树形查看、生成实体类 |
| 辅助工具 | XML 工具 | 校验并定位错误行列、格式化、树形查看、生成实体类 |
| 辅助工具 | 时间戳工具 | 当前时间 / 时区 / 本机 IP、时间戳与时间互转 |
| 辅助工具 | HTTP 工具 | 发送请求、查看响应与响应头、请求历史 |
| 辅助工具 | WebService 调试 | 解析 WSDL、列出方法、填写参数发送 SOAP、查看响应 |
| 辅助工具 | 图片转文字 | 粘贴截图 / 拖入图片、调用 Windows 系统 OCR 识别 |
| 辅助工具 | 图片工具 | PNG / JPG / BMP / GIF / TIFF / ICO 转换、批量处理、缩放、旋转、水印 |
| 辅助工具 | PDF 工具 | 合并、拆分提取页、转图片、图片转 PDF、页面旋转 |

### 全局特性

- 单实例运行（默认二次启动只把已有窗口叫回前台，可在设置里开启多开）
- 最小化到托盘、开机自启、显示 / 隐藏全局快捷键
- 深 / 浅主题即时切换，窗口大小与位置记忆（含多显示器边界校验）
- 配置保存在注册表 `HKCU\Software\CommTool`，程序目录不产生任何文件，拷贝 exe 即可带走
- 配置自动留一份上一版备份，支持「恢复上次配置」「恢复默认设置」
- 在线更新：关于弹窗 / 托盘菜单可手动检查，启动后自动静默检查（设置里可关）；从 GitHub Releases 下载、校验后自替换并重启，失败自动回滚
- 命令行快速启动：`CommTool.exe --tab=comm` 直接打开指定工具，`--tab=comm --cfg=comm` 顺带打开该工具设置

## 运行要求

- Windows 7 SP1 及以上，.NET Framework 4.5（系统自带）
- 图片转文字、PDF 渲染调用 Windows 10 10240+ 内置 OCR / PDF 组件，旧系统不支持这两项
- 数据库工具所需的第三方提供程序（Oracle / Npgsql / MySql / SQLite 等 DLL）与羚云通讯主程序共用，不随本项目内嵌；运行时从程序目录及其 `Lib`、`bin` 子目录按名称加载

## 构建

使用 Visual Studio 2017 及以上打开 `CommTool.sln` 即可编译；也可在开发者命令提示符中直接执行：

```bat
build.cmd
```

产物输出到 `bin\Release\CommTool.exe`。

## 目录结构

```text
CommTool/
├── CommTool.sln            # 解决方案
├── CommTool.csproj         # 工程文件
├── icon.ico                # 应用图标
├── build.cmd               # Release 构建脚本
└── src/
    ├── Program.cs          # 入口、程序集解析、异常兜底
    ├── ShellWindow.cs      # 无边框主窗口、导航、标签页
    ├── Cfg.cs              # 配置模型与注册表读写
    ├── Tools.cs            # 工具注册表（新增工具在此登记）
    ├── Styles.cs / Theme.cs / Ui.cs / Icons.cs  # 主题与基础 UI 组件
    ├── Pages/              # 各工具页面
    ├── Update/             # 在线更新：检查、下载校验、自替换、弹窗
    ├── Db/  Ftp/  Img/  Json/  NetDiag/  Ocr/  Pdf/  Ws/  Xml/  # 工具核心实现
    └── AssemblyInfo.cs     # 程序集元数据与版本号
```

## 版本记录

详见 [CHANGELOG.md](CHANGELOG.md)。

## 许可证

[MIT](LICENSE)
