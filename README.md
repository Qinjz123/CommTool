# CommTool · 通讯调试工具箱

面向通讯联调与现场排障的 Windows 桌面工具集。17 个常用工具集成在单个可执行文件中，无需安装、不写配置文件，深色 / 浅色主题、窗口位置与各工具参数自动记忆。

- 技术栈：C# / WPF / .NET Framework 4.5（Windows 系统自带，无需额外安装运行时）
- 当前版本：`v1.0.3`
- 作者：Qinjz
- 仓库：<https://github.com/Qinjz123/CommTool>

## 功能概览

- **通讯调试**：串口调试、网口调试、网络诊断、FTP
- **数据处理**：文本转换与编解码、数据库查询、Excel 读取
- **辅助工具**：文件 / 内容搜索、JSON / XML、时间戳、HTTP、WebService、图片转文字、图片处理、PDF 处理

共 17 个工具，覆盖联调、数据处理与日常排障。

## 主要特性

- 单文件免安装，配置存于注册表，拷走 exe 即用
- 深 / 浅色主题、最小化到托盘、开机自启、全局快捷键、窗口位置记忆
- 单实例运行，配置自动备份，支持恢复与重置
- 内置在线检查更新，自动下载校验、替换并重启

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
