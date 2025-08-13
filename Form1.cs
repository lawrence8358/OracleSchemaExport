using System;
using System.Collections.Generic;
using System.Data;
using System.Windows.Forms;
using System.IO;
using Oracle.ManagedDataAccess.Client;
using System.Threading.Tasks;

namespace OracleSchemaExport
{
    public partial class Form1 : Form
    {

        #region Members

        public string ConnectionString = string.Empty;
        private List<SqlObjectModel> sqlObjectList = new List<SqlObjectModel>();

        #endregion

        #region Constructor

        public Form1()
        {
            InitializeComponent();

            // 允許跨執行緒操作控件
            Form.CheckForIllegalCrossThreadCalls = false;
        }

        #endregion

        #region Events

        private void Form1_Load(object sender, EventArgs e)
        {
            Properties.Settings setting = new Properties.Settings();
            this.Input_Connection.Text = setting.ConnectionString;
            this.Input_TableDescription.Text = setting.TableName;

            // 初始化狀態列
            this.toolStripProgressBar1.Visible = true;
            this.toolStripProgressBar1.Value = 0;
            this.toolStripStatusLabel1.Text = "請選取資料表";
        }

        private void Button_Connection_Click(object sender, EventArgs e)
        {
            try
            {
                ConnectionString = this.Input_Connection.Text.Trim();
                var tableName = this.Input_TableDescription.Text.Trim();

                LoadTableList(tableName);

                Properties.Settings setting = new Properties.Settings();
                setting.ConnectionString = ConnectionString;
                setting.TableName = tableName;
                setting.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString());
            }
        }

        private async void Button_Export_Click(object sender, EventArgs e)
        {
            try
            {
                List<string> tables = new List<string>();

                for (int i = 0; i < this.Input_CheckBoxList.Items.Count; i++)
                {
                    if (this.Input_CheckBoxList.GetItemChecked(i))
                    {
                        tables.Add(this.Input_CheckBoxList.Items[i].ToString());
                    }
                }

                if (tables.Count > 0)
                {
                    // 初始化進度條
                    this.toolStripProgressBar1.Minimum = 0;
                    this.toolStripProgressBar1.Maximum = tables.Count;
                    this.toolStripProgressBar1.Value = 0;
                    this.toolStripStatusLabel1.Text = "準備開始匯出...";

                    // 禁用匯出按鈕防止重複點擊
                    this.Button_Export.Enabled = false;

                    // 使用 Task.Run 在背景執行
                    await Task.Run(() => ExportTableMarkdowns(tables));

                    // 完成後重置狀態
                    this.toolStripProgressBar1.Value = tables.Count;
                    this.toolStripStatusLabel1.Text = $"匯出完成！共處理 {tables.Count} 個資料表";
                    this.Button_Export.Enabled = true;

                    MessageBox.Show("Markdown 文件已產生到應用程式目錄下的 doc 資料夾內。");
                }
                else
                {
                    MessageBox.Show("請先選擇要產出的資料表");
                }
            }
            catch (Exception ex)
            {
                // 錯誤時重置狀態
                this.toolStripStatusLabel1.Text = "匯出失敗";
                this.Button_Export.Enabled = true;
                MessageBox.Show(ex.ToString());
            }
        }

        #endregion

        #region Methods

        /// <summary>
        /// 載入資料表清單
        /// </summary>
        private void LoadTableList(string tableNamePattern)
        {
            using (OracleConnection conn = new OracleConnection(ConnectionString))
            using (OracleCommand cmd = conn.CreateCommand())
            {
                conn.Open();
                cmd.CommandText = @"SELECT DISTINCT 
                                        t.table_name AS TableName, 
                                        c.table_type AS TableType, 
                                        c.Comments,
                                        TO_CHAR(o.created, 'YYYY-MM-DD HH24:MI:SS') AS CreateDate,
                                        TO_CHAR(o.last_ddl_time, 'YYYY-MM-DD HH24:MI:SS') AS LastModifyDate
                                    FROM ALL_TABLES t
                                    LEFT JOIN ALL_TAB_COMMENTS c ON t.table_name = c.table_name
                                    LEFT JOIN ALL_OBJECTS o ON t.table_name = o.object_name AND o.object_type = 'TABLE'
                                    WHERE t.table_name LIKE :TableName
                                    ORDER BY t.table_name";
                cmd.Parameters.Add("TableName", tableNamePattern);

                this.Input_CheckBoxList.Items.Clear();
                this.sqlObjectList.Clear();

                using (OracleDataReader dr = cmd.ExecuteReader())
                {
                    while (dr.Read())
                    {
                        this.Input_CheckBoxList.Items.Add(dr["TableName"].ToString());
                        this.sqlObjectList.Add(new SqlObjectModel
                        {
                            Name = dr["TableName"].ToString(),
                            Schema = dr["Comments"].ToString(),
                            Type = dr["TableType"].ToString(), // TABLE or VIEW
                            CreateDate = dr["CreateDate"].ToString(),
                            LastModifyDate = dr["LastModifyDate"].ToString()
                        });
                    }
                }
            }
        }

        /// <summary>
        /// 批次產生所有 Table/View 的 Markdown 文件
        /// </summary>
        private void ExportTableMarkdowns(List<string> tables)
        {
            int processedCount = 0;

            foreach (var tableName in tables)
            {
                // 更新狀態標籤顯示目前處理的資料表：已處理數量 / 總數量
                processedCount++;
                this.toolStripStatusLabel1.Text = $"{processedCount} / {tables.Count} - 正在處理: {tableName}";
                this.toolStripProgressBar1.Value = processedCount;

                var obj = this.sqlObjectList.Find(x => x.Name == tableName);
                if (obj == null) continue;

                // 統一放置到執行目錄底下的 doc 資料夾內
                string docFolder = Path.Combine(Application.StartupPath, "doc");
                if (!Directory.Exists(docFolder))
                {
                    Directory.CreateDirectory(docFolder);
                }
                string fileName = Path.Combine(docFolder, $"{tableName}.md");

                var sb = new System.Text.StringBuilder();
                // 標題與基本資訊
                sb.AppendLine($"# {tableName}");
                sb.AppendLine($"+ 名稱 : {obj.Schema}");
                sb.AppendLine($"+ 類型 : {obj.Type}");
                sb.AppendLine($"+ 建立日期時間 : {obj.CreateDate}");
                sb.AppendLine($"+ 最後修改日期時間 : {obj.LastModifyDate}");
                sb.AppendLine();

                // 欄位資訊 (依 GetOracleSchema 欄位)
                sb.AppendLine("## 欄位資訊");
                sb.AppendLine("| 欄位名稱 | 資料型別 | 允許空值 | 預設值 | 欄位說明 | PK | FK |");
                sb.AppendLine("|--|--|--|--|--|--|--|");

                DataTable dt = GetOracleSchema(tableName, obj);
                for (int i = 0; i < dt.Rows.Count; i++)
                {
                    var row = dt.Rows[i];
                    string colName = row["COLUMN_NAME"].ToString();
                    string dataType = row["DATA_TYPE"].ToString();
                    // Date 型態不顯示長度
                    if (row["DATA_LENGTH"] != DBNull.Value && !string.IsNullOrEmpty(row["DATA_LENGTH"].ToString()) && !dataType.ToUpper().Contains("DATE"))
                        dataType += $"({row["DATA_LENGTH"]})";
                    string nullable = row["IS_NULLABLE"].ToString() == "V" ? "Y" : "N";
                    string def = row["DATA_DEFAULT"].ToString().Trim();
                    string comment = row["COLUMN_COMMENT"].ToString().Trim();
                    string pk = row["IS_PRIMARY_KEY"].ToString();
                    string fk = row["IS_FOREIGN_KEY"].ToString();
                    sb.AppendLine($"| {colName} | {dataType} | {nullable} | {def} | {comment} | {pk} | {fk} |");
                }

                sb.AppendLine();
                sb.AppendLine("## Constraints");
                sb.AppendLine("| 約束名稱 | 約束類型 | 欄位名稱 | 欄位位置 |");
                sb.AppendLine("|--|--|--|--|");

                // 取得主鍵約束資訊
                DataTable pkDt = GetOraclePrimaryKeys(tableName, obj);
                for (int i = 0; i < pkDt.Rows.Count; i++)
                {
                    var row = pkDt.Rows[i];
                    string constraintName = row["CONSTRAINT_NAME"].ToString();
                    string constraintType = "PRIMARY KEY";
                    string columnName = row["COLUMN_NAME"].ToString();
                    string position = row["POSITION"].ToString();
                    sb.AppendLine($"| {constraintName} | {constraintType} | {columnName} | {position} |");
                }

                sb.AppendLine();
                sb.AppendLine("## Foreign Keys");
                sb.AppendLine("| 約束名稱 | 欄位名稱 | 參照表格 | 參照欄位 | 欄位位置 |");
                sb.AppendLine("|--|--|--|--|--|");

                // 取得外來鍵約束資訊
                DataTable fkDt = GetOracleForeignKeys(tableName, obj);
                for (int i = 0; i < fkDt.Rows.Count; i++)
                {
                    var row = fkDt.Rows[i];
                    string constraintName = row["CONSTRAINT_NAME"].ToString();
                    string columnName = row["COLUMN_NAME"].ToString();
                    string refTableName = row["REF_TABLE_NAME"].ToString();
                    string refColumnName = row["REF_COLUMN_NAME"].ToString();
                    string position = row["POSITION"].ToString();
                    sb.AppendLine($"| {constraintName} | {columnName} | {refTableName} | {refColumnName} | {position} |");
                }

                sb.AppendLine();
                sb.AppendLine("## Indexes");
                sb.AppendLine("| 索引名稱 | 索引類型 | 唯一性 | 欄位名稱 | 欄位位置 | 排序 |");
                sb.AppendLine("|--|--|--|--|--|--|");

                // 取得索引資訊
                DataTable indexDt = GetOracleIndexes(tableName, obj);
                for (int i = 0; i < indexDt.Rows.Count; i++)
                {
                    var row = indexDt.Rows[i];
                    string indexName = row["INDEX_NAME"].ToString();
                    string indexType = row["INDEX_TYPE"].ToString();
                    string uniqueness = row["UNIQUENESS"].ToString();
                    string columnName = row["COLUMN_NAME"].ToString();
                    string columnPosition = row["COLUMN_POSITION"].ToString();
                    string descend = row["DESCEND"].ToString();
                    sb.AppendLine($"| {indexName} | {indexType} | {uniqueness} | {columnName} | {columnPosition} | {descend} |");
                }

                sb.AppendLine();
                sb.AppendLine("## Trigger");
                sb.AppendLine("| 觸發器名稱 | 觸發事件 | 觸發器類型 | 表格名稱 | 狀態 |");
                sb.AppendLine("|--|--|--|--|--|");

                // 取得觸發器資訊
                DataTable triggerDt = GetOracleTriggers(tableName, obj);
                for (int i = 0; i < triggerDt.Rows.Count; i++)
                {
                    var row = triggerDt.Rows[i];
                    string triggerName = row["TRIGGER_NAME"].ToString();
                    string triggeringEvent = row["TRIGGERING_EVENT"].ToString();
                    string triggerType = row["TRIGGER_TYPE"].ToString();
                    string tableNameValue = row["TABLE_NAME"].ToString();
                    string status = row["STATUS"].ToString();
                    sb.AppendLine($"| {triggerName} | {triggeringEvent} | {triggerType} | {tableNameValue} | {status} |");
                }

                sb.AppendLine();

                File.WriteAllText(fileName, sb.ToString(), System.Text.Encoding.UTF8);
            }
        }

        /// <summary>
        /// 取得 Oracle 資料表的結構資訊
        /// </summary>
        private DataTable GetOracleSchema(string tableName, SqlObjectModel obj)
        {
            DataTable dt = new DataTable();

            // https://blog.darkthread.net/blog/get-oracle-schema-info/
            string commText = $@"
                SELECT
                    (CASE WHEN uc.constraint_type = 'P' THEN 'V' ELSE '' END) AS IS_PRIMARY_KEY,
                    (CASE WHEN ac.constraint_type = 'R' THEN 'V' ELSE '' END) AS IS_FOREIGN_KEY,
                    (CASE WHEN col.NULLABLE = 'Y' THEN 'V' ELSE '' END) AS IS_NULLABLE,
                    col.COLUMN_NAME AS COLUMN_NAME,
                    NVL(comm.comments, '') AS COLUMN_COMMENT,
                    col.DATA_TYPE AS DATA_TYPE,
                    CASE 
                        WHEN col.DATA_TYPE IN ('DATE', 'TIMESTAMP') THEN NULL
                        ELSE NVL(col.DATA_LENGTH, col.CHAR_LENGTH) 
                    END AS DATA_LENGTH,
                    col.DATA_DEFAULT AS DATA_DEFAULT,
                    (CASE WHEN ac.constraint_type = 'R' THEN r.table_name || ' (' || ac.constraint_name || ')' ELSE '' END) AS FK_REFERENCE
                FROM 
                    ALL_TAB_COLUMNS col
                    -- 取得欄位中文註解
                    LEFT JOIN ALL_COL_COMMENTS comm ON col.OWNER = comm.OWNER AND col.TABLE_NAME = comm.TABLE_NAME AND col.COLUMN_NAME = comm.COLUMN_NAME
                    -- 取得主鍵欄位
                    LEFT JOIN (
                        SELECT cu.TABLE_NAME, cu.COLUMN_NAME, au.CONSTRAINT_TYPE
                        FROM ALL_CONS_COLUMNS cu
                        JOIN ALL_CONSTRAINTS au ON cu.CONSTRAINT_NAME = au.CONSTRAINT_NAME AND cu.OWNER = au.OWNER
                        WHERE au.CONSTRAINT_TYPE = 'P'
                    ) uc ON col.TABLE_NAME = uc.TABLE_NAME AND col.COLUMN_NAME = uc.COLUMN_NAME
                    -- 取得外來鍵欄位
                    LEFT JOIN (
                        SELECT cu.TABLE_NAME, cu.COLUMN_NAME, au.CONSTRAINT_TYPE, au.CONSTRAINT_NAME
                        FROM ALL_CONS_COLUMNS cu
                        JOIN ALL_CONSTRAINTS au ON cu.CONSTRAINT_NAME = au.CONSTRAINT_NAME AND cu.OWNER = au.OWNER
                        WHERE au.CONSTRAINT_TYPE = 'R'
                    ) ac ON col.TABLE_NAME = ac.TABLE_NAME AND col.COLUMN_NAME = ac.COLUMN_NAME
                    -- 取得外來鍵關聯表資訊
                    LEFT JOIN ALL_CONSTRAINTS r ON ac.CONSTRAINT_NAME = r.CONSTRAINT_NAME AND ac.CONSTRAINT_TYPE = 'R'
                WHERE 
                    col.TABLE_NAME = '{tableName}'
                ORDER BY col.COLUMN_ID
            ";

            using (OracleConnection conn = new OracleConnection(ConnectionString))
            using (OracleDataAdapter oda = new OracleDataAdapter(commText, conn))
            {
                conn.Open();
                // DefaultValue 是 LONG 型態不好處理，但在 NET 中只需要設定 InitialLONGFetchSize 即可
                // 設定 LONG 型別的初始讀取大小，-1 表示讀取完整的 LONG 資料
                oda.SelectCommand.InitialLONGFetchSize = -1;
                oda.Fill(dt);
            }

            return dt;
        }

        /// <summary>
        /// 取得 Oracle 資料表的主鍵約束資訊
        /// </summary>
        private DataTable GetOraclePrimaryKeys(string tableName, SqlObjectModel obj)
        {
            DataTable dt = new DataTable();

            string commText = $@"
                SELECT 
                    C.OWNER, 
                    C.TABLE_NAME, 
                    C.CONSTRAINT_NAME,
                    D.POSITION, 
                    D.COLUMN_NAME  
                FROM 
                    ALL_CONSTRAINTS C 
                    INNER JOIN ALL_CONS_COLUMNS D ON C.OWNER = D.OWNER AND C.CONSTRAINT_NAME = D.CONSTRAINT_NAME
                WHERE 
                    C.CONSTRAINT_TYPE = 'P' AND C.TABLE_NAME = '{tableName}'
                ORDER BY C.TABLE_NAME, D.POSITION
            ";

            using (OracleConnection conn = new OracleConnection(ConnectionString))
            using (OracleDataAdapter oda = new OracleDataAdapter(commText, conn))
            {
                conn.Open();
                oda.Fill(dt);
            }

            return dt;
        }

        /// <summary>
        /// 取得 Oracle 資料表的外來鍵約束資訊
        /// </summary>
        private DataTable GetOracleForeignKeys(string tableName, SqlObjectModel obj)
        {
            DataTable dt = new DataTable();

            string commText = $@"
                SELECT 
                    C.OWNER, 
                    C.TABLE_NAME, 
                    C.CONSTRAINT_NAME,
                    D.POSITION, 
                    D.COLUMN_NAME,
                    R.TABLE_NAME AS REF_TABLE_NAME,
                    RD.COLUMN_NAME AS REF_COLUMN_NAME
                FROM 
                    ALL_CONSTRAINTS C 
                    INNER JOIN ALL_CONS_COLUMNS D ON C.OWNER = D.OWNER AND C.CONSTRAINT_NAME = D.CONSTRAINT_NAME
                    LEFT JOIN ALL_CONSTRAINTS R ON C.R_CONSTRAINT_NAME = R.CONSTRAINT_NAME
                    LEFT JOIN ALL_CONS_COLUMNS RD ON R.CONSTRAINT_NAME = RD.CONSTRAINT_NAME AND D.POSITION = RD.POSITION
                WHERE
                    C.CONSTRAINT_TYPE = 'R' AND C.TABLE_NAME = '{tableName}'
                ORDER BY C.TABLE_NAME, D.POSITION
            ";

            using (OracleConnection conn = new OracleConnection(ConnectionString))
            using (OracleDataAdapter oda = new OracleDataAdapter(commText, conn))
            {
                conn.Open();
                oda.Fill(dt);
            }

            return dt;
        }

        /// <summary>
        /// 取得 Oracle 資料表的觸發器資訊
        /// </summary>
        private DataTable GetOracleTriggers(string tableName, SqlObjectModel obj)
        {
            DataTable dt = new DataTable();

            string commText = $@"
                SELECT 
                    TRIGGER_NAME,
                    TRIGGER_TYPE,
                    TRIGGERING_EVENT,
                    TABLE_NAME,
                    STATUS,
                    DESCRIPTION,
                    TRIGGER_BODY
                FROM ALL_TRIGGERS
                WHERE TABLE_NAME = '{tableName}'
                ORDER BY TRIGGER_NAME
            ";

            using (OracleConnection conn = new OracleConnection(ConnectionString))
            using (OracleDataAdapter oda = new OracleDataAdapter(commText, conn))
            {
                conn.Open();
                oda.Fill(dt);
            }

            return dt;
        }

        /// <summary>
        /// 取得 Oracle 資料表的索引資訊
        /// </summary>
        private DataTable GetOracleIndexes(string tableName, SqlObjectModel obj)
        {
            DataTable dt = new DataTable();

            string commText = $@"
                SELECT 
                    I.TABLE_OWNER, 
                    I.TABLE_NAME, 
                    I.INDEX_NAME, 
                    I.INDEX_TYPE,
                    I.UNIQUENESS, 
                    C.COLUMN_POSITION, 
                    C.COLUMN_NAME, 
                    C.DESCEND
                FROM 
                    ALL_INDEXES I 
                    INNER JOIN ALL_IND_COLUMNS C ON I.TABLE_OWNER = C.TABLE_OWNER AND I.INDEX_NAME = C.INDEX_NAME
                WHERE 
                    I.TABLE_NAME = '{tableName}'
                ORDER BY I.TABLE_NAME, I.INDEX_NAME, C.COLUMN_POSITION
            ";

            using (OracleConnection conn = new OracleConnection(ConnectionString))
            using (OracleDataAdapter oda = new OracleDataAdapter(commText, conn))
            {
                conn.Open();
                oda.Fill(dt);
            }

            return dt;
        }

        #endregion

    }
}
