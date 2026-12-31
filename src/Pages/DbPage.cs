using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CommTool
{
    public class DbPage : Grid, IClosable, IConfigurable
    {
        TextBox _sql;
        TextBlock _statInfo, _resultInfo;
        StackPanel _stat;
        Border _chip;
        ListBox _tables;
        DataGrid _grid;
        DbConnection _conn;
        Button _btnConn;

        public DbPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());

            Children.Add(BuildBar());

            var q = BuildSql();
            q.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(q, 1);
            Children.Add(q);

            var ws = BuildResult();
            ws.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(ws, 2);
            Children.Add(ws);
        }

        FrameworkElement BuildBar()
        {
            _chip = Ui.Chip(Sum());
            _chip.Cursor = Cursors.Hand;
            _chip.ToolTip = "点击修改数据库连接";
            _chip.MouseLeftButtonUp += (s, e) => OpenSettings();

            _statInfo = Ui.Muted(Info(), 11.5);
            _statInfo.FontFamily = Ui.Mono;
            _stat = Ui.Stat("未连接", false);

            _btnConn = Ui.BtnPri("连接数据库", (s, e) =>
            {
                if (_conn != null && _conn.State == ConnectionState.Open) CloseConn();
                else { try { EnsureConn(); } catch (Exception ex) { Overlay.Error("连接失败：" + ex.Message); } }
            });

            var dp = Ui.Bar(Ui.Row(10, _chip, _statInfo, _stat),
                Ui.Row(6, Ui.Btn("设置", (s, e) => OpenSettings()), _btnConn));
            return Ui.Panel(dp, 7);
        }

        string Sum()
        {
            var c = Cfg.S.Db;
            var k = DbDefs.Parse(c.Type);
            string s = DbDefs.Summary(k, c);
            return s.Length == 0 ? DbDefs.Name(k) + " · 未配置" : DbDefs.Name(k) + " · " + s;
        }

        string Info()
        {
            var c = Cfg.S.Db;
            string user = string.IsNullOrEmpty(c.User) ? "（未填）" : c.User;
            return string.Format("UserID {0} · 连接超时 {1}s", user, c.ConnTimeout);
        }

        void RefreshSum()
        {
            var t = _chip.Child as TextBlock;
            if (t != null) t.Text = Sum();
            _statInfo.Text = Info();
        }

        FrameworkElement BuildSql()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = Ui.Bar(Ui.Row(8, Ui.Txt("SQL 查询", 12.5, false, true, false), Ui.Muted("目前只支持 select 语句", 10.5)), null);
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            _sql = Ui.Area(Cfg.S.Db.Sql, true);
            _sql.Height = 54;
            _sql.TextChanged += (s, e) => Cfg.S.Db.Sql = _sql.Text;
            Grid.SetRow(_sql, 1);
            g.Children.Add(_sql);

            var row = Ui.Row(8,
                Ui.Btn("执行 Sql", true, false, (s, e) => Exec()),
                Ui.Btn("清空", false, false, (s, e) => _sql.Text = ""),
                Ui.Muted("点击左侧表名可快速生成查询", 10.5));
            row.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(row, 2);
            g.Children.Add(row);

            return Ui.Panel(g, 12);
        }

        FrameworkElement BuildResult()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            // 左：表 / 视图
            var lg = new Grid();
            lg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            lg.RowDefinitions.Add(new RowDefinition());
            var lhead = Ui.Bar(Ui.Txt("表 / 视图", 12.5, false, true, false), null);
            lhead.Margin = new Thickness(0, 0, 0, 8);
            lg.Children.Add(lhead);

            _tables = new ListBox { Style = Styles.PickList() };
            _tables.MouseDoubleClick += (s, e) => PickTable();
            _tables.MouseRightButtonUp += OnTableRightClick;
            Ui.Res(_tables, Control.ForegroundProperty, Theme.KText);
            _tables.FontSize = 11.5;
            var lbox = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(4, 6, 4, 6), BorderThickness = new Thickness(1) };
            Ui.Res(lbox, Border.BackgroundProperty, Theme.KLog);
            Ui.Res(lbox, Border.BorderBrushProperty, Theme.KLine);
            lbox.Child = _tables;
            Grid.SetRow(lbox, 1);
            lg.Children.Add(lbox);

            var left = Ui.Panel(lg, 12);
            left.Margin = new Thickness(0, 0, 10, 0);
            g.Children.Add(left);

            // 右：结果
            var rg = new Grid();
            rg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rg.RowDefinitions.Add(new RowDefinition());

            _resultInfo = Ui.Muted("0 行", 10.5);
            var rhead = Ui.Bar(Ui.Row(8, Ui.Txt("查询结果", 12.5, false, true, false), _resultInfo), null);
            rhead.Margin = new Thickness(0, 0, 0, 8);
            rg.Children.Add(rhead);

            _grid = new DataGrid { Style = Styles.Grid() };
            var rbox = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 4, 0, 4), BorderThickness = new Thickness(1), ClipToBounds = true };
            Ui.Res(rbox, Border.BackgroundProperty, Theme.KLog);
            Ui.Res(rbox, Border.BorderBrushProperty, Theme.KLine);
            rbox.Child = _grid;
            Grid.SetRow(rbox, 1);
            rg.Children.Add(rbox);

            var right = Ui.Panel(rg, 12);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);

            return g;
        }

        void PickTable()
        {
            var name = _tables.SelectedItem as string;
            if (name == null) return;
            _sql.Text = "select * from " + name;
            try { EnsureConn(); Exec(); } catch (Exception ex) { Overlay.Error(ex.Message); }
        }

        // ---------------- 右键：查询表 / 查询字段 ----------------
        void OnTableRightClick(object sender, MouseButtonEventArgs e)
        {
            var name = NameAt(e.GetPosition(_tables));
            if (name == null) return;
            _tables.SelectedItem = name;

            var cm = MenuKit.Build("查询表", "查询字段");
            ((MenuItem)cm.Items[0]).Click += (s, a) => QueryTable(name);
            ((MenuItem)cm.Items[1]).Click += (s, a) => ShowColumns(name);
            cm.PlacementTarget = _tables;
            cm.IsOpen = true;
            e.Handled = true;
        }

        /// <summary>右键点在哪个表名上；点在空白处返回 null。</summary>
        string NameAt(Point p)
        {
            var d = _tables.InputHitTest(p) as DependencyObject;
            while (d != null && !(d is ListBoxItem)) d = VisualTreeHelper.GetParent(d);
            var lbi = d as ListBoxItem;
            return lbi == null ? null : lbi.Content as string;
        }

        void QueryTable(string name)
        {
            _sql.Text = "select * from " + name;
            Exec();
        }

        /// <summary>
        /// 列出某张表的全部字段与类型。跟老程序一样用 where 1=0 取空结果集的 schema，
        /// 类型优先取数据库自己的类型名（VARCHAR / NUMBER …），取不到再退回 .NET 类型名。
        /// </summary>
        void ShowColumns(string name)
        {
            try
            {
                EnsureConn();
                using (var cmd = _conn.CreateCommand())
                {
                    cmd.CommandText = "select * from " + name + " where 1=0";
                    cmd.CommandTimeout = Cfg.S.Db.CmdTimeout;
                    using (var rd = cmd.ExecuteReader())
                    {
                        DataTable schema = rd.GetSchemaTable();
                        var dt = new DataTable();
                        dt.Columns.Add("字段名");
                        dt.Columns.Add("字段类型");
                        if (schema != null)
                        {
                            bool hasDbType = schema.Columns.Contains("DataTypeName");
                            foreach (DataRow r in schema.Rows)
                            {
                                string fn = Convert.ToString(r["ColumnName"]);
                                string ft = hasDbType ? Convert.ToString(r["DataTypeName"]) : "";
                                if (string.IsNullOrEmpty(ft))
                                {
                                    var t = r["DataType"] as Type;
                                    ft = t == null ? "" : t.Name;
                                }
                                dt.Rows.Add(fn, ft);
                            }
                        }
                        _grid.ItemsSource = dt.DefaultView;
                        _resultInfo.Text = name + " · " + dt.Rows.Count + " 个字段";
                    }
                }
            }
            catch (Exception ex)
            {
                Overlay.Error("读取字段失败：" + ex.Message);
            }
        }

        // ---------------- 连接 ----------------
        void EnsureConn()
        {
            if (_conn != null && _conn.State == ConnectionState.Open) return;
            CloseConn();
            DbConnection c = DbDefs.Create(Cfg.S.Db);
            c.ConnectionString = DbDefs.RunStr(Cfg.S.Db);
            c.Open();
            _conn = c;
            Ui.SetStat(_stat, true, "已连接");
            _btnConn.Content = "断开";
            _btnConn.Style = Ui.BtnStyle(false, false);
            LoadTables();
        }

        void CloseConn()
        {
            try
            {
                if (_conn != null)
                {
                    if (_conn.State == ConnectionState.Open) _conn.Close();
                    _conn.Dispose();
                }
            }
            catch { }
            _conn = null;
            Ui.SetStat(_stat, false, "未连接");
            if (_btnConn != null)
            {
                _btnConn.Content = "连接数据库";
                _btnConn.Style = Ui.BtnStyle(true, false);
            }
        }

        string ConnStr()
        {
            return DbDefs.RunStr(Cfg.S.Db);
        }

        void LoadTables()
        {
            _tables.Items.Clear();
            try
            {
                var dt = _conn.GetSchema("Tables");
                var names = new List<string>();
                foreach (DataRow r in dt.Rows)
                {
                    string n = null;
                    if (dt.Columns.Contains("TABLE_NAME")) n = r["TABLE_NAME"].ToString();
                    if (string.IsNullOrEmpty(n)) continue;
                    if (!names.Contains(n)) names.Add(n);
                }
                names.Sort();
                foreach (var n in names) _tables.Items.Add(n);
            }
            catch (Exception ex)
            {
                _tables.Items.Add("（读取表失败：" + ex.Message + "）");
            }
        }

        void Exec()
        {
            var sql = _sql.Text.Trim();
            if (sql.Length == 0) return;
            if (!sql.ToLower().StartsWith("select"))
            {
                Overlay.Error("目前只支持 select 语句");
                return;
            }
            try
            {
                EnsureConn();
                using (var cmd = _conn.CreateCommand())
                {
                    cmd.CommandText = sql;
                    cmd.CommandTimeout = Cfg.S.Db.CmdTimeout;
                    using (var rd = cmd.ExecuteReader())
                    {
                        var dt = new DataTable();
                        for (int i = 0; i < rd.FieldCount; i++) dt.Columns.Add(rd.GetName(i));
                        while (rd.Read())
                        {
                            var row = dt.NewRow();
                            for (int i = 0; i < rd.FieldCount; i++)
                            {
                                var v = rd.GetValue(i);
                                row[i] = v == DBNull.Value ? "" : v.ToString();
                            }
                            dt.Rows.Add(row);
                            if (dt.Rows.Count >= 500) break;
                        }
                        _grid.ItemsSource = dt.DefaultView;
                        _resultInfo.Text = dt.Rows.Count + " 行" + (dt.Rows.Count >= 500 ? "（已截断）" : "");
                    }
                }
            }
            catch (Exception ex)
            {
                Overlay.Error("执行失败：" + ex.Message);
            }
        }

        // ---------------- 设置 ----------------
        void OpenSettings()
        {
            // 保存后：摘要跟着变、旧连接作废；要连库点页面上那排「连接数据库」，
            // 表列表、查询都在外面这一层做，弹窗里只管配置。
            DbDialog.Open(() =>
            {
                RefreshSum();
                CloseConn();
            });
        }

        public void OpenConfig() { OpenSettings(); }

        public void OnClose()
        {
            CloseConn();
        }
    }
}
