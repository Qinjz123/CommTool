using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Data.Odbc;
using System.Data.OleDb;
using System.Data.SqlClient;
using System.IO;
using System.Reflection;

namespace CommTool
{
    /// <summary>
    /// 数据库驱动（DbProviderFactory）的取用。
    ///
    /// 本程序会放到「通讯程序」根目录下运行，所以 Oracle / PostgreSQL / MySQL / SQLite
    /// 直接用主程序自带的那几个 dll —— 与主程序 DbFactory 里用的是同一套 provider：
    ///     Oracle   Oracle.ManagedDataAccess.dll   Oracle.ManagedDataAccess.Client
    ///     Pg       Npgsql.dll                     Npgsql
    ///     MySQL    MySql.Data.dll                 MySql.Data.MySqlClient
    ///     SQLite   System.Data.SQLite.dll         System.Data.SQLite（配 x86/x64 的 Interop）
    /// SqlServer / Access(ODBC) / Access2007(OleDb) 是 .NET 自带的，不需要外部文件。
    ///
    /// 全程反射加载，编译期不引用这些 dll：dll 不在时程序照样能起来，
    /// 只有真正去连这一种库的时候才提示缺文件，不会一开机就崩。
    /// </summary>
    static class DbDriver
    {
        class Ext
        {
            public string File;      // 要找到的 dll 文件名
            public string Factory;   // 里面的 DbProviderFactory 类型全名
            public string Product;   // 提示用的产品名
        }

        static readonly Dictionary<DbKind, DbProviderFactory> _cache = new Dictionary<DbKind, DbProviderFactory>();

        /// <summary>外部驱动：dll 文件名 + 工厂类型。没列在这里的类型走 .NET 内置的。</summary>
        static Ext Meta(DbKind k)
        {
            switch (k)
            {
                case DbKind.Oracle:
                    return new Ext { File = "Oracle.ManagedDataAccess.dll", Factory = "Oracle.ManagedDataAccess.Client.OracleClientFactory", Product = "Oracle" };
                case DbKind.MySql:
                    return new Ext { File = "MySql.Data.dll", Factory = "MySql.Data.MySqlClient.MySqlClientFactory", Product = "MySQL" };
                case DbKind.PostgreSQL:
                    return new Ext { File = "Npgsql.dll", Factory = "Npgsql.NpgsqlFactory", Product = "PostgreSQL" };
                case DbKind.SQLite:
                    return new Ext { File = "System.Data.SQLite.dll", Factory = "System.Data.SQLite.SQLiteFactory", Product = "SQLite" };
                default:
                    return null;
            }
        }

        /// <summary>拿这个库类型的 provider 工厂，拿不到就抛带处理办法的异常。</summary>
        public static DbProviderFactory Get(DbKind k)
        {
            DbProviderFactory f;
            if (_cache.TryGetValue(k, out f)) return f;

            Ext meta = Meta(k);
            if (meta == null)
            {
                switch (k)
                {
                    case DbKind.SqlServer: f = SqlClientFactory.Instance; break;
                    case DbKind.Access2007: f = OleDbFactory.Instance; break;
                    default: f = OdbcFactory.Instance; break;   // Access(.mdb) / 借这一档连别的 ODBC 库
                }
            }
            else
            {
                f = LoadExt(meta);
            }

            _cache[k] = f;
            return f;
        }

        static DbProviderFactory LoadExt(Ext meta)
        {
            string path = Find(meta.File);
            if (path == null)
            {
                throw new Exception(
                    "找不到 " + meta.File + "。\r\n\r\n"
                    + "本程序要连 " + meta.Product + " 时，和通讯主程序共用驱动，"
                    + "请把 CommTool.exe 放在通讯程序目录下（和 LingYun.Interface.FrmMain.exe 同级），"
                    + "或把 " + meta.File + " 复制到 CommTool.exe 旁边。");
            }

            Assembly asm;
            try
            {
                // LoadFrom：依赖（如 Npgsql 的 System.ValueTuple）会去 dll 所在目录找，
                // 正好是通讯程序目录里的那一套。
                asm = Assembly.LoadFrom(path);
            }
            catch (Exception ex)
            {
                throw new Exception("加载 " + meta.File + " 失败：" + ex.Message + "\r\n路径：" + path);
            }

            Type t = asm.GetType(meta.Factory, false);
            if (t == null)
            {
                throw new Exception(meta.File + " 里没有找到 " + meta.Factory + "。\r\n"
                    + "这个 dll 可能不是主程序用的版本，请换成通讯程序目录下的那一份。\r\n路径：" + path);
            }

            // 各家的工厂都有 public static Instance，优先用它（Oracle 的是单例）
            var pi = t.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            if (pi != null)
            {
                var v = pi.GetValue(null, null) as DbProviderFactory;
                if (v != null) return v;
            }

            try { return Activator.CreateInstance(t, true) as DbProviderFactory; }
            catch (Exception ex) { throw new Exception("创建 " + meta.Product + " 驱动失败：" + ex.Message); }
        }

        /// <summary>
        /// 在程序目录（含常见的子目录）里找 dll。
        /// 通讯程序把 SQLite 的 Interop 放在 x86/x64 子目录，dll 本身在根目录，
        /// 这里只找驱动 dll 本身，Interop 由 System.Data.SQLite 自己按位数去取。
        /// </summary>
        internal static string Find(string file)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            if (string.IsNullOrEmpty(dir)) return null;

            var dirs = new List<string>();
            dirs.Add(dir);
            foreach (var sub in new string[] { "Lib", "lib", "bin", "Bin", "libs", "dll", "DLL" })
                dirs.Add(Path.Combine(dir, sub));

            // 万一把本程序放进了通讯程序的某个子目录，也往上一层找一次
            var up = Directory.GetParent(dir.TrimEnd('\\'));
            if (up != null) dirs.Add(up.FullName);

            foreach (var d in dirs)
            {
                try
                {
                    string p = Path.Combine(d, file);
                    if (File.Exists(p)) return p;
                }
                catch { }
            }
            return null;
        }

        /// <summary>这个库类型是否已经能用了（用于设置弹窗里给个提前提示，不抛异常）</summary>
        public static string Check(DbKind k)
        {
            Ext meta = Meta(k);
            if (meta == null) return null;
            return Find(meta.File) == null ? "缺少 " + meta.File : null;
        }
    }
}
