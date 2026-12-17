using System;
using System.Text;
using System.Linq;
using System.Collections.Generic;

namespace QueryTree.Engine
{
    public class DatabaseTableNode : DataSourceNode, ICollapsibleQueryNode, IRequireConfiguration
    {
		public void Configure(IList<ITableInfo> tables)
		{
			if (Table == null) return;

			Columns = new List<string>();
			ColumnTypes = new List<string>();
			TableMissing = false;

			if (Table.Length == 0) return; // not configured yet

			// The table name is quoted in the SQL, but it must also be one the schema
			// introspection reported: an unknown name never reaches the database. Only
			// record it here; the error is raised when this node's SQL is built, so a
			// leftover node on a dropped table doesn't break unrelated nodes.
			var table = tables.FirstOrDefault(t => t.DisplayName == Table);
			if (table == null)
			{
				TableMissing = true;
				return;
			}

			foreach (var column in table.Columns)
			{
				Columns.Add(column.Name);
				ColumnTypes.Add(column.DataType);
			}
		}

        public string Table
        {
            get;
            set;
        }

        public override bool IsConfigured()
        {
            return !string.IsNullOrEmpty(Table);
        }

        public override void UpdateSettings(Dictionary<string, object> settings)
        {
            base.UpdateSettings(settings);

            if (settings.ContainsKey("Table"))
            {
                Table = (string)settings["Table"];
            }
            else
            {
                Table = "";
            }
        }

        /// <summary>
        /// Special version of the GetColumnName for database tables, which 
        /// selects the actual table_name.column_name rather than the aliased 
        /// name(e.g.node_xxx.Column_x).
        /// </summary>
        /// <param name="colNumber">Col number.</param>
        public string GetRawColumnName(int colNumber)
        {
            var col = Columns[colNumber];

            string colSpecifier;

            colSpecifier = string.Format("{0}.{1}", GetTableAlias(), QuoteName(col));

            if (IsCaseTyoStringType(ColumnTypes[colNumber]))
            {
                if (DatabaseType == DatabaseType.SQLServer)
                {
                    colSpecifier = string.Format("CONVERT(NVARCHAR(MAX), {0})", colSpecifier);
                }
                else if (DatabaseType == DatabaseType.PostgreSQL)
                {
                    colSpecifier = string.Format("cast({0} as text)", colSpecifier);
                }
                else if (DatabaseType == DatabaseType.Snowflake)
                {
                    // VARIANT / OBJECT / ARRAY / GEOGRAPHY / GEOMETRY: their text (JSON / WKT) form
                    colSpecifier = string.Format("TO_VARCHAR({0})", colSpecifier);
                }
                //else
                //{
                    // MySQL doesn't have any cast to sting types at this stage
                //}
            }
            return colSpecifier;
        }

        protected string GetDbSelectColumns()
        {
            var sql = new StringBuilder();
            var sep = "";

            foreach (var colNumber in Enumerable.Range(0, Columns.Count))
            {
                sql.AppendFormat("{0}{1} AS Column_{2:D}", sep, GetRawColumnName(colNumber), colNumber);
                sep = ",";
            }

            return sql.ToString();
        }

        /// <summary>True when <see cref="Table"/> is not in the schema passed to <see cref="Configure"/>.</summary>
        public bool TableMissing { get; private set; }

        /// <summary>Throws <see cref="QueryDefinitionException"/> if the table isn't in the schema.</summary>
        public void EnsureTableExists()
        {
            if (TableMissing)
            {
                throw new QueryDefinitionException("The table '" + Table + "' does not exist in this database.");
            }
        }

        public string GetDatabaseTable()
        {
            EnsureTableExists();

            // '[schema].[table]' / '"schema"."table"' / '`table`', escaping the closing quote
            // character inside each part.
            return SqlDialect.QuoteTableName(DatabaseType, Table);
        }

        public string GetTableFrom()
        {
            return string.Format(" FROM {0} AS {1} ", GetDatabaseTable(), GetTableAlias());
        }

        public string GetDatabaseFrom()
        {
            return GetDatabaseTable();  // In most cases, bit after the FROM clause will just be 'FROM XXX', but joins may return 'FROM XXX JOIN YYY ON XXX.A = YYY.B';    
        }

        public override string GetQuerySql()
        {
            return string.Format("SELECT {0} FROM {1} AS {2}", GetDbSelectColumns(), GetDatabaseTable(), GetTableAlias());
        }
    }
}
