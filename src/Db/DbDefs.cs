using System;
using System.Collections.Generic;
using System.Data.Common;

namespace CommTool
{
    /// <summary>七种数据库类型，顺序与主程序「数据库连接配置」左栏 radioButton1..7 一致。</summary>
    public enum DbKind
    {
        Access = 0,
        SqlServer = 1,
        SQLite = 2,
        MySql = 3,
        Oracle = 4,
        Access2007 = 5,
        PostgreSQL = 6
    }

    public enum DbFieldKind
    {
        /// <summary>普通文本</summary>
        Text = 0,
        /// <summary>密码（显示成圆点）</summary>
        Password = 1,
        /// <summary>文件路径：输入框 + 「选择…」</summary>
        File = 2
    }

    /// <summary>右栏的一行参数。纯展示，值统一回写到 DbCfg。</summary>
    public class DbField
    {
        public string Key;
        public string Label;
        public string Hint;
        public DbFieldKind Kind;
        /// <summary>必填 —— 口径照着主程序 GetConnectStr() 的真实依赖标，不按直觉</summary>
        public bool Required;
        /// <summary>该类型下填了也不进连接串（目前只有 SqlServer 的 Port）：灰显、不计入项数</summary>
        public bool NotUsed;
        /// <summary>占满整列的宽输入（Search Path / 验证SQL）</summary>
        public bool Wide;
        public string Value = "";
    }

    /// <summary>
    /// 数据库类型定义：参数行、连接串、验证 SQL、真正建连接时用的 provider。
    /// 连接串拼装逐字照抄主程序 DataBaseEntity.GetConnectStr()；
    /// provider 与主程序 DbFactory 一致（Oracle/Npgsql/MySql/SQLite 用通讯程序目录下的 dll）。
    /// </summary>
    static class DbDefs
    {
        public static readonly DbKind[] Order = new DbKind[]
        {
            DbKind.Access, DbKind.SqlServer, DbKind.SQLite, DbKind.MySql,
            DbKind.Oracle, DbKind.Access2007, DbKind.PostgreSQL
        };

        public static DbKind Parse(string name)
        {
            if (string.IsNullOrEmpty(name)) return DbKind.Access;
            switch (name.Trim().ToLower())
            {
                case "sqlserver":
                case "sqlservice":      // 旧配置里的写法
                case "mssql": return DbKind.SqlServer;
                case "sqlite": return DbKind.SQLite;
                case "mysql": return DbKind.MySql;
                case "oracle": return DbKind.Oracle;
                case "access2007":
                case "accdb": return DbKind.Access2007;
                case "postgresql":
                case "postgres":
                case "pgsql": return DbKind.PostgreSQL;
                default: return DbKind.Access;
            }
        }

        public static string Name(DbKind k)
        {
            switch (k)
            {
                case DbKind.SqlServer: return "SqlServer";
                case DbKind.SQLite: return "SQLite";
                case DbKind.MySql: return "MySQL";
                case DbKind.Oracle: return "Oracle";
                case DbKind.Access2007: return "Access2007";
                case DbKind.PostgreSQL: return "PostgreSQL";
                default: return "Access";
            }
        }

        /// <summary>未选中时左栏的小字：这个类型要填哪几样</summary>
        public static string FieldsText(DbKind k)
        {
            switch (k)
            {
                case DbKind.SqlServer: return "Ip · 库名 · 账号 · 密码";
                case DbKind.SQLite: return "路径 · 账号 · 密码";
                case DbKind.MySql: return "Ip · 端口 · 库名 · 账号 · 密码";
                case DbKind.Oracle: return "Ip · 端口 · 服务名 · 账号 · 密码";
                case DbKind.Access2007: return "路径 · 密码";
                case DbKind.PostgreSQL: return "Ip · 端口 · 库名 · 账号 · 密码 · Schema";
                default: return "路径 · 账号 · 密码 · 连接串";
            }
        }

        /// <summary>底部提示条正文（照抄主程序 DbParams.HintBody）</summary>
        public static string Hint(DbKind k)
        {
            switch (k)
            {
                case DbKind.SqlServer:
                    return "Ip 可填 127.0.0.1，也可填 .\\电脑名称 走本机实例（实例名一并写在 Ip 里，如 .\\SQLEXPRESS）。"
                         + "Port 在 SqlServer 下不参与连接串，连接串里写的是 Data Source=Ip。";
                case DbKind.SQLite:
                    return "数据库路径选 .db / .db3 文件；走 System.Data.SQLite 驱动（通讯程序目录下的 System.Data.SQLite.dll），"
                         + "不需要装 ODBC 驱动。账号、密码不参与连接串。";
                case DbKind.MySql:
                    return "Ip 可填 127.0.0.1 或 .\\电脑名称；端口默认 3306。"
                         + "连接串固定带 SslMode=None —— 老版本 MySQL 服务端不支持 SSL 握手，带上会连不上。";
                case DbKind.Oracle:
                    return "Ip 可填 127.0.0.1 或 .\\电脑名称；「数据库名/服务名」留空时直接用 Ip:Port 作数据源。"
                         + "走 Oracle.ManagedDataAccess（通讯程序目录下的那一份），不需要装 Oracle 客户端。";
                case DbKind.Access2007:
                    return "需要装 Microsoft ACE OLEDB 12.0 驱动（Access 2007 及以上的 .accdb 用这个）。"
                         + "这个类型只用到数据库路径和密码两项，账号不参与连接串。";
                case DbKind.PostgreSQL:
                    return "Ip 可填 127.0.0.1 或 .\\电脑名称；端口默认 5432。"
                         + "Search Path 填 schema 名（如 nova_lis），留空则连接串里不加这一项、用默认 schema。"
                         + "走 Npgsql（通讯程序目录下的 Npgsql.dll）。";
                default:
                    return "「Search Path」里可以直接填一整条 ODBC 连接串，例如 DSN=lab40;"
                         + "（lab40 为 ODBC 中设置的数据源名称）—— 填了它就会整串覆盖掉上面的自动拼装。"
                         + "「验证SQL」是点「测试连接」时执行的那句，留空则用默认的 SELECT Now() as value1；"
                         + "连 Firebird 等默认这句不认的库时，填上它认的那句即可"
                         + "（Firebird：SELECT CURRENT_TIMESTAMP as value1 FROM RDB$DATABASE）。";
            }
        }

        // ---------------- 参数行 ----------------

        static DbField T(string key, string label, bool req, string val, string hint)
        {
            var f = new DbField { Key = key, Label = label, Required = req, Value = val ?? "", Hint = hint };
            return f;
        }

        static DbField P(string key, string label, bool req, string val)
        {
            var f = new DbField { Key = key, Label = label, Required = req, Value = val ?? "", Kind = DbFieldKind.Password };
            return f;
        }

        static DbField F(string key, string label, bool req, string val, string hint)
        {
            var f = new DbField { Key = key, Label = label, Required = req, Value = val ?? "", Hint = hint, Kind = DbFieldKind.File };
            return f;
        }

        public static List<DbField> Build(DbKind k, DbCfg c)
        {
            var rows = new List<DbField>();
            switch (k)
            {
                case DbKind.SqlServer:
                    rows.Add(T("Ip", "Ip", true, c.Ip, "127.0.0.1 或 .\\电脑名称"));
                    rows.Add(new DbField { Key = "Port", Label = "Port", Value = c.Port ?? "", NotUsed = true, Hint = "不填" });
                    rows.Add(T("DbName", "数据库名", true, c.DbName, "如 lis6"));
                    rows.Add(T("User", "UserID", true, c.User, "如 sa"));
                    rows.Add(P("Pwd", "PWD", true, c.Pwd));
                    break;

                case DbKind.SQLite:
                    rows.Add(F("Path", "数据库路径", true, c.Path, "选择 .db / .db3 文件"));
                    rows.Add(T("User", "UserID", false, c.User, "按需填写"));
                    rows.Add(P("Pwd", "PWD", false, c.Pwd));
                    break;

                case DbKind.MySql:
                    rows.Add(T("Ip", "Ip", true, c.Ip, "127.0.0.1 或 .\\电脑名称"));
                    rows.Add(T("Port", "Port", true, c.Port, "3306"));
                    rows.Add(T("DbName", "数据库名", true, c.DbName, "如 lis6"));
                    rows.Add(T("User", "UserID", true, c.User, "如 root"));
                    rows.Add(P("Pwd", "PWD", true, c.Pwd));
                    break;

                case DbKind.Oracle:
                    rows.Add(T("Ip", "Ip", true, c.Ip, "127.0.0.1 或 .\\电脑名称"));
                    rows.Add(T("Port", "Port", true, c.Port, "1521"));
                    rows.Add(T("DbName", "数据库名", false, c.DbName, "服务名，可留空"));
                    rows.Add(T("User", "UserID", true, c.User, "如 system"));
                    rows.Add(P("Pwd", "PWD", true, c.Pwd));
                    break;

                case DbKind.Access2007:
                    rows.Add(F("Path", "数据库路径", true, c.Path, "选择 .accdb / .mdb 文件"));
                    rows.Add(P("Pwd", "PWD", false, c.Pwd));
                    break;

                case DbKind.PostgreSQL:
                    rows.Add(T("Ip", "Ip", true, c.Ip, "127.0.0.1 或 .\\电脑名称"));
                    rows.Add(T("Port", "Port", true, c.Port, "5432"));
                    rows.Add(T("DbName", "数据库名", true, c.DbName, "如 lims6_dev"));
                    rows.Add(T("User", "UserID", true, c.User, "如 postgres"));
                    rows.Add(P("Pwd", "PWD", true, c.Pwd));
                    {
                        var f = T("SearchPath", "Search Path", false, c.SearchPath, "schema 名，可留空");
                        f.Wide = true;
                        rows.Add(f);
                    }
                    break;

                default: // Access
                    rows.Add(F("Path", "数据库路径", true, c.Path, "选择 .mdb / .accdb 文件"));
                    rows.Add(T("User", "UserID", false, c.User, "如 admin"));
                    rows.Add(P("Pwd", "PWD", false, c.Pwd));
                    {
                        var f = T("SearchPath", "Search Path", false, c.SearchPath, "留空则自动生成");
                        f.Wide = true;
                        rows.Add(f);
                        var g = T("CheckSql", "验证SQL", false, c.CheckSql, "留空则执行 SELECT Now() as value1");
                        g.Wide = true;
                        rows.Add(g);
                    }
                    break;
            }
            return rows;
        }

        /// <summary>把行上的值收回配置（灰显行跳过，免得把别的类型填过的值清掉）</summary>
        public static void Push(List<DbField> rows, DbCfg c)
        {
            if (rows == null || c == null) return;
            foreach (var r in rows)
            {
                if (r.NotUsed) continue;
                string v = r.Value == null ? "" : r.Value;
                switch (r.Key)
                {
                    case "Path": c.Path = v; break;
                    case "Ip": c.Ip = v; break;
                    case "Port": c.Port = v; break;
                    case "DbName": c.DbName = v; break;
                    case "User": c.User = v; break;
                    case "Pwd": c.Pwd = v; break;
                    case "SearchPath": c.SearchPath = v; break;
                    case "CheckSql": c.CheckSql = v; break;
                }
            }
        }

        /// <summary>该类型参与连接串的参数项数（左栏徽章 + 右栏「共 N 项」）</summary>
        public static int Count(DbKind k)
        {
            int n = 0;
            foreach (var r in Build(k, new DbCfg())) if (!r.NotUsed) n++;
            return n;
        }

        /// <summary>左栏选中时的小字：当前连的是哪个库</summary>
        public static string Summary(DbKind k, DbCfg c)
        {
            if (c == null) return "";
            string ip = (c.Ip ?? "").Trim();
            string port = (c.Port ?? "").Trim();
            string name = (c.DbName ?? "").Trim();
            switch (k)
            {
                case DbKind.SqlServer: return (ip + "/" + name).Trim('/');
                case DbKind.MySql:
                case DbKind.Oracle:
                case DbKind.PostgreSQL:
                    {
                        string s = ip + (port.Length == 0 ? "" : ":" + port) + "/" + name;
                        if (k == DbKind.PostgreSQL && (c.SearchPath ?? "").Trim().Length > 0) s += " · " + c.SearchPath.Trim();
                        return s.Trim('/');
                    }
                default: return (c.Path ?? "").Trim();
            }
        }

        // ---------------- 连接串 ----------------

        /// <summary>与主程序 DataBaseEntity.GetConnectStr() 完全一致的连接串</summary>
        public static string ConnStr(DbCfg c)
        {
            DbKind k = Parse(c.Type);
            switch (k)
            {
                case DbKind.SqlServer:
                    return string.Format("Data Source={0};Initial Catalog={1};User ID={2};Password={3};", c.Ip, c.DbName, c.User, c.Pwd);
                case DbKind.MySql:
                    return string.Format("Server={0};Port={1};Database={2};Uid={3};Pwd={4};SslMode=None;", c.Ip, c.Port, c.DbName, c.User, c.Pwd);
                case DbKind.SQLite:
                    // 主程序 GetConnectStr 这里写的是 ODBC 串，但它 DBFactory 建连接用的是
                    // System.Data.SQLite（SQLiteConnection），那句 ODBC 串它其实解析不了。
                    // 本工具跟着用 System.Data.SQLite，所以直接给原生的 Data Source。
                    return "Data Source=" + c.Path + ";";
                case DbKind.Oracle:
                    {
                        string port = ((c.Port ?? "").Length > 0 && (c.Ip ?? "").IndexOf(':') < 0) ? ":" + c.Port : "";
                        if (string.IsNullOrEmpty(c.DbName))
                            return string.Format("Data Source={0};User ID={1};Password={2};Persist Security Info=True;Pooling=true;Min Pool Size=1;", c.Ip + port, c.User, c.Pwd);
                        return string.Format("Data Source=//{0}/{1};User ID={2};Password={3};Persist Security Info=True;Pooling=true;Min Pool Size=1;", c.Ip + port, c.DbName, c.User, c.Pwd);
                    }
                case DbKind.Access2007:
                    return string.Format("Provider=Microsoft.ACE.OLEDB.12.0;Data Source={0};Jet OLEDB:Database Password={1};", c.Path, c.Pwd);
                case DbKind.PostgreSQL:
                    {
                        string s = string.Format("Host={0};Port={1};Database={2};Username={3};Password={4};SslMode=Prefer;", c.Ip, c.Port, c.DbName, c.User, c.Pwd);
                        if (!string.IsNullOrEmpty(c.SearchPath)) s += "Search Path=" + c.SearchPath + ";";
                        return s;
                    }
                default:
                    if (!string.IsNullOrEmpty(c.SearchPath)) return c.SearchPath;
                    return string.Format("driver=Microsoft Access Driver (*.mdb);Dbq={0};UID={1};PWD={2}", c.Path, c.User, c.Pwd);
            }
        }

        /// <summary>把密码换成 **** 后的连接串（预览用；换字段而不是字符串替换，避免改坏别处）</summary>
        public static string MaskedConnStr(DbCfg c)
        {
            DbCfg copy = c.Clone();
            if (!string.IsNullOrEmpty(copy.Pwd)) copy.Pwd = "****";
            return ConnStr(copy);
        }

        /// <summary>
        /// 真正建连接时用的串。与 ConnStr 基本相同，只多一处：
        /// MySql 补 Allow Zero DateTime，老库里的 0000-00-00 不会让读取直接抛异常。
        /// Oracle / PostgreSQL / SQLite 已经和主程序用同一套原生 provider，串不用再转。
        /// </summary>
        public static string RunStr(DbCfg c)
        {
            if (Parse(c.Type) == DbKind.MySql) return ConnStr(c) + "Allow Zero DateTime=True;";
            return ConnStr(c);
        }

        /// <summary>测试连接 / 查询表时执行的验证 SQL（照抄主程序 GetNowSql）</summary>
        public static string NowSql(DbCfg c)
        {
            switch (Parse(c.Type))
            {
                case DbKind.SqlServer: return "SELECT GETDATE() as value1";
                case DbKind.MySql: return "SELECT NOW() as value1";
                case DbKind.SQLite: return "SELECT datetime('now') as value1";
                case DbKind.Oracle: return "select sysdate as value1 from dual";
                case DbKind.PostgreSQL: return "SELECT NOW()";
                default:
                    if (!string.IsNullOrEmpty(c.CheckSql)) return c.CheckSql;
                    return "SELECT Now() as value1";
            }
        }

        /// <summary>按类型取 provider 建空连接（连不上的错误由调用方 catch 显示）</summary>
        public static DbConnection Create(DbCfg c)
        {
            var f = DbDriver.Get(Parse(c.Type));
            DbConnection conn = f.CreateConnection();
            conn.ConnectionString = RunStr(c);
            return conn;
        }

        /// <summary>跑一句 SQL 取第一行第一列，返回可显示的文字（主程序那条「连接成功 · xxx ms · 值」）</summary>
        public static string Probe(DbCfg c, out long ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using (var conn = Create(c))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = NowSql(c);
                    object v = cmd.ExecuteScalar();
                    sw.Stop();
                    ms = sw.ElapsedMilliseconds;
                    return v == null || v == DBNull.Value ? "" : v.ToString();
                }
            }
        }
    }
}
