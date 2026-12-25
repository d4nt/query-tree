using System;
using System.Collections.Generic;
using System.Text;
using System.Linq;

namespace QueryTree.Engine
{
    public enum DatabaseType
    {
        MySQL = 0,
        PostgreSQL = 3,
        SQLServer = 1,
        // Values are stored in saved connections: never renumber. 2 is left unused.
        Snowflake = 4
    }
    
    /// <summary>
    /// One ORDER BY term: a column of the node and its direction. Normally an output column
    /// (Column_n). A hidden key is a sort column that a Select left out: the node's SQL still
    /// returns it, as SortKey_n (n counts the node's hidden keys), but it isn't in GetColumns()
    /// and so never reaches the result.
    /// </summary>
    internal readonly record struct SortKey(int ColumnIndex, bool Ascending, bool Hidden = false)
    {
        /// <summary>The key's unquoted column alias in the node's SQL.</summary>
        public string ColumnName => string.Format("{0}_{1:D}", Hidden ? "SortKey" : "Column", ColumnIndex);
    }

    /// <summary>How a column can break ties in a page's ORDER BY. In order of preference: the lowest wins.</summary>
    internal enum TieBreak
    {
        /// <summary>Not at all: its type can't be ordered by, or isn't known to be.</summary>
        None,
        /// <summary>By the start of its value only (MySQL text, see <see cref="NodeBase.TieBreakForType"/>).</summary>
        Prefix,
        /// <summary>By its value.</summary>
        Value
    }

    public abstract class NodeBase
    {
        public DatabaseType DatabaseType = DatabaseType.MySQL;

        public string ClientId { get; set; }

        /// <summary>
        /// Where user-typed values go while SQL is being built (bind parameters, or literals
        /// when the SQL is only displayed). Set by <see cref="Query"/> before each build.
        /// </summary>
        internal SqlValues Values { get; set; }

        /// <summary>The SQL text for a user-typed value: never concatenate such values into SQL.</summary>
        protected string ValueSql(string value)
        {
            return (Values ?? new SqlValues(DatabaseType, inline: true)).Text(value);
        }

        protected List<int> SortColumnIndexes = new List<int>() { 0 };
        protected List<bool> SortDirections = new List<bool>() { true }; // True == ascending

		/// <summary>
		/// Returns a SQL query which will be used to define a view. This view 
		/// will be selected from by the NodeBase.get_select_sql code.The 
		/// results of that will be passed via the process_data method before 
		/// being returned to the client
		/// </summary>
		/// <returns>The query string.</returns>
		public abstract string GetQuerySql();
		
        public abstract bool IsConfigured();

		public virtual void UpdateSettings(Dictionary<string, object> settings)
        {

		}

        /// <summary>
        /// The order a Sort node gave this node's rows, as keys over this node's own columns
        /// (including hidden ones, see <see cref="SortKey"/>, which <see cref="GetQuerySql"/> must
        /// then return), or null when no Sort applies. The order can't be left to an inner query: SQL treats a
        /// derived table or CTE as unordered, and MySQL really does drop its ORDER BY once the
        /// enclosing query filters, joins or selects from it. So each row-preserving node
        /// (Filter, Select, Join, Extract) carries its input's order forward and the fetch query
        /// writes it once, on the outermost SELECT.
        /// </summary>
        internal virtual IList<SortKey> GetRowOrder()
        {
            return null;
        }

        /// <summary>
        /// How a node that reads this one refers to one of its sort keys. Overridden by Join, which
        /// a later node may collapse into its own query.
        /// </summary>
        internal virtual string GetRawSortKeyName(SortKey key)
        {
            return string.Format("{0}.{1}", GetNodeAlias(), key.ColumnName);
        }

        /// <summary>
        /// The ORDER BY terms: the Sort order carried to this node (<see cref="GetRowOrder"/>),
        /// else the node's default. A sort column that no longer exists (index -1: renamed or
        /// removed upstream) is skipped rather than written as "Column_-1"; if none remain, the
        /// default order (first column ascending) keeps the ORDER BY, and ROW_NUMBER() paging, valid.
        /// <para>
        /// A page needs <paramref name="tieBreakers"/>: the database may order tied rows differently
        /// for each page, so that a row repeats on one and never appears on another. The node's
        /// other columns (ascending) follow the sort keys, so that only rows equal in all of them tie.
        /// Columns that may not be orderable are left out (<see cref="GetTieBreak"/>), as is MySQL
        /// text after the first <see cref="MaxPrefixTieBreakers"/> such columns.
        /// </para>
        /// </summary>
        /// <param name="qualifier">Table alias to qualify the columns with (so that an output
        /// column named like "Column_1" can't capture the term), or null.</param>
        /// <param name="tieBreakers">Add the remaining columns, for a query that returns one page.</param>
        protected string GetSortColumns(string qualifier = null, bool tieBreakers = false)
        {
            var prefix = qualifier == null ? "" : qualifier + ".";
            var order = GetRowOrder();
            var keys = order != null && order.Count > 0
                ? order
                : Enumerable.Range(0, SortColumnIndexes.Count)
                    .Where(i => SortColumnIndexes[i] >= 0)
                    .Select(i => new SortKey(SortColumnIndexes[i], GetSortDirection(i) == "ASC"))
                    .ToList();

            if (keys.Count == 0)
            {
                keys = new List<SortKey> { new SortKey(0, Ascending: true) };
            }

            var terms = keys
                .Select(k => string.Format("{0}{1} {2}", prefix, k.ColumnName, k.Ascending ? "ASC" : "DESC"))
                .ToList();

            if (tieBreakers)
            {
                // Each column once: SQL Server refuses an ORDER BY that names one twice.
                var used = keys.Where(k => !k.Hidden).Select(k => k.ColumnIndex).ToHashSet();
                var prefixes = 0;
                for (var i = 0; i < GetColumns().Count; i++)
                {
                    var tieBreak = used.Contains(i) ? TieBreak.None : GetTieBreak(i);
                    if (tieBreak == TieBreak.Prefix && ++prefixes > MaxPrefixTieBreakers)
                    {
                        continue;
                    }

                    if (tieBreak != TieBreak.None)
                    {
                        terms.Add(string.Format(tieBreak == TieBreak.Prefix ? "SUBSTRING({0}Column_{1:D},1,100) ASC" : "{0}Column_{1:D} ASC", prefix, i));
                    }
                }
            }

            return String.Join(",", terms);
        }

        /// <summary>
        /// The most <see cref="TieBreak.Prefix"/> terms in one ORDER BY. Their total size counts too
        /// (see <see cref="TieBreakForType"/>): on MySQL 8.4 with its default sort buffer,
        /// error 1038 starts at 18 to 21 utf8mb4_unicode_ci columns, however short the text. The rest is left for the user's own sort keys, which aren't shortened.
        /// </summary>
        internal const int MaxPrefixTieBreakers = 10;

        /// <summary>
        /// How output column <paramref name="column"/> can break ties. Asked only for columns the
        /// user didn't choose to sort by, where a term the database refuses would break a working
        /// report, so each node answers for its own columns and "don't know" is
        /// <see cref="TieBreak.None"/>.
        /// </summary>
        internal virtual TieBreak GetTieBreak(int column)
        {
            return TieBreak.None;
        }

        // Column types (as INFORMATION_SCHEMA names them, plus common short names) that every
        // dialect that has them can ORDER BY. A list of what works, not of what doesn't: types not
        // named here (json, PostgreSQL arrays and geometric types, SQL Server image and geography,
        // MySQL blobs, extension types, ...) are taken as not orderable.
        private static readonly HashSet<string> OrderableTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // numbers and booleans
            "INTEGER", "INT", "SMALLINT", "TINYINT", "MEDIUMINT", "BIGINT", "DECIMAL", "NUMERIC", "FLOAT", "DOUBLE", "REAL",
            "DOUBLE PRECISION", "MONEY", "SMALLMONEY", "SMALLSERIAL", "SERIAL", "BIGSERIAL", "OID", "BIT", "BIT VARYING", "BOOL", "BOOLEAN",
            // text (SQL Server's own TEXT is excluded in TieBreakForType)
            "VARCHAR", "NVARCHAR", "CHAR", "NCHAR", "CHARACTER VARYING", "CHARACTER", "TEXT", "TINYTEXT", "MEDIUMTEXT", "LONGTEXT",
            "NAME", "ENUM", "SET",
            // dates and times (TIMESTAMP is a rowversion on SQL Server: orderable too)
            "DATE", "DATETIME", "DATETIME2", "SMALLDATETIME", "DATETIMEOFFSET", "TIME", "TIMESTAMP", "YEAR", "INTERVAL",
            "TIMESTAMP WITHOUT TIME ZONE", "TIMESTAMP WITH TIME ZONE", "TIME WITHOUT TIME ZONE", "TIME WITH TIME ZONE",
            // identifiers, short binary values, network addresses
            "UNIQUEIDENTIFIER", "UUID", "ROWVERSION", "BINARY", "VARBINARY", "BYTEA", "INET", "CIDR", "MACADDR", "MACADDR8", "JSONB"
        };

        /// <summary>How a table column of this type, as a Data Table node returns it, can break ties.</summary>
        internal TieBreak TieBreakForType(string colType)
        {
            if (!IsOrderableType(colType))
            {
                return TieBreak.None;
            }

            // MySQL copies the sort keys whole into its sort buffer (256 KB by default) and fails
            // with "Out of sort memory" (1038) when some 15 rows don't fit: one 20,000-character
            // text is enough. Text and binary columns are therefore compared by their start.
            return DatabaseType == DatabaseType.MySQL && !(IsNumberType(colType) || IsDateType(colType) || IsBoolType(colType)
                    || MySqlShortTypes.Contains(colType))
                ? TieBreak.Prefix
                : TieBreak.Value;
        }

        private static readonly HashSet<string> MySqlShortTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "TIME", "YEAR", "ENUM", "SET" };

        private bool IsOrderableType(string colType)
        {
            if (string.IsNullOrEmpty(colType))
            {
                return false;
            }

            switch (DatabaseType)
            {
                case DatabaseType.SQLServer:
                    // text and ntext can't be sorted. xml and user-defined types are read as NVARCHAR(MAX).
                    return IsCaseTyoStringType(colType)
                        || (OrderableTypes.Contains(colType) && !colType.Equals("TEXT", StringComparison.OrdinalIgnoreCase));
                case DatabaseType.PostgreSQL:
                    // xml and user-defined types (enums, citext, ...) are read as text.
                    return IsCaseTyoStringType(colType) || OrderableTypes.Contains(colType);
                case DatabaseType.MySQL:
                    return OrderableTypes.Contains(colType);
                case DatabaseType.Snowflake:
                    // Semi-structured and spatial types count as text: they are read with TO_VARCHAR.
                    return IsNumberType(colType) || IsTextType(colType) || IsDateType(colType) || IsBoolType(colType)
                        || OrderableTypes.Contains(colType);
            }

            return false;
        }

        protected string QuoteName(string name)
        {
            return SqlDialect.QuoteIdentifier(DatabaseType, name);
        }

        protected virtual string GetSelectColumns()
        {
            var i = 0;
            return String.Join(",", GetColumns().Select(c => string.Format("Column_{0:D} AS {1}", i++, QuoteName(c))));
        }

        protected string GetSortDirection(int i)
        {
            if (SortDirections.Count > i && SortDirections[i])
            {
                return "ASC";
            }
            else
            {
                return "DESC";
            }
        }

        // Snowflake type names as INFORMATION_SCHEMA.COLUMNS reports them (NUMBER, FLOAT, TEXT,
        // TIMESTAMP_NTZ, ...), their synonyms, and the names the Snowflake .NET driver reports
        // for result columns (FIXED, REAL). Case-insensitive.
        private static readonly HashSet<string> SnowflakeNumberTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "NUMBER", "DECIMAL", "NUMERIC", "INT", "INTEGER", "BIGINT", "SMALLINT", "TINYINT", "BYTEINT",
            "FLOAT", "FLOAT4", "FLOAT8", "DOUBLE", "DOUBLE PRECISION", "REAL", "FIXED"
        };

        /// <summary>Semi-structured and spatial types: read as text (TO_VARCHAR) by Data Table nodes.</summary>
        private static readonly HashSet<string> SnowflakeSemiStructuredTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "VARIANT", "OBJECT", "ARRAY", "GEOGRAPHY", "GEOMETRY"
        };

        private static readonly HashSet<string> SnowflakeTextTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "VARCHAR", "CHAR", "CHARACTER", "CHAR VARYING", "CHARACTER VARYING", "NCHAR", "NVARCHAR", "NVARCHAR2",
            "NCHAR VARYING", "STRING", "TEXT",
            "VARIANT", "OBJECT", "ARRAY", "GEOGRAPHY", "GEOMETRY"
        };

        private static readonly HashSet<string> SnowflakeDateTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DATE", "DATETIME", "TIME", "TIMESTAMP", "TIMESTAMP_NTZ", "TIMESTAMP_LTZ", "TIMESTAMP_TZ",
            "TIMESTAMP WITHOUT TIME ZONE", "TIMESTAMP WITH TIME ZONE", "TIMESTAMP WITH LOCAL TIME ZONE"
        };

        protected bool IsNumberType(string colType)
        {
            var numericDataTypes = new List<string>() { "INTEGER", "INT", "SMALLINT", "TINYINT", "MEDIUMINT", "BIGINT", "DECIMAL", "NUMERIC", "FLOAT", "DOUBLE", "REAL", "MONEY", "SMALLMONEY", "DOUBLE PRECISION", "SMALLSERIAL", "SERIAL", "BIGSERIAL" };

            switch (DatabaseType) {
                case DatabaseType.PostgreSQL:
                    // POSTGRES TYPES = ["SMALLINT", "INTEGER", "BIGINT", "DECIMAL", "NUMERIC", "REAL", "DOUBLE PRECISION", "SMALLSERIAL", "SERIAL", "BIGSERIAL", "MONEY"]

                case DatabaseType.SQLServer:
                case DatabaseType.MySQL:
                    return numericDataTypes.Contains(colType.ToUpper());
                case DatabaseType.Snowflake:
                    return SnowflakeNumberTypes.Contains(colType);
            }

            return false;
        }

        protected bool IsTextType(string colType)
        {
            var quotedTypes = new List<string>() { "VARCHAR", "NVARCHAR", "CHAR", "NCHAR", "ENUM", "XML", "CHARACTER VARYING", "CHARACTER", "TEXT", "USER-DEFINED", "LONGTEXT" };

            switch (DatabaseType)
            {
                case DatabaseType.PostgreSQL:
                // # POSTGRES TYPES = ["CHARACTER VARYING", "VARCHAR", "CHARACTER", "CHAR", "TEXT", "TIMESTAMP WITHOUT TIME ZONE", "TIMESTAMP WITH TIME ZONE", "DATE", "TIME WITHOUT TIME ZONE", "TIME WITH TIME ZONE", "INTERVAL", "USER-DEFINED"]

                case DatabaseType.SQLServer:
                case DatabaseType.MySQL:
                    return quotedTypes.Contains(colType.ToUpper());
                case DatabaseType.Snowflake:
                    return SnowflakeTextTypes.Contains(colType);
            }

            return false;
        }

        protected bool IsBoolType(string colType)
        {
            var quotedTypes = new List<string>() { "BIT", "BOOL", "BOOLEAN" };

            switch (DatabaseType)
            {
                case DatabaseType.PostgreSQL:
                case DatabaseType.SQLServer:
                case DatabaseType.MySQL:
                case DatabaseType.Snowflake:
                    return quotedTypes.Contains(colType.ToUpper());
            }

            return false;
        }

        protected bool IsQuotedType(string colType)
        {
            return IsTextType(colType) || IsDateType(colType);
        }

        protected bool IsDateType(string colType)
        {
			var dateTypes = new List<string>() { "DATE", "DATETIME", "TIMESTAMP WITHOUT TIME ZONE", "TIMESTAMP", "TIMESTAMP WITH TIME ZONE", "TIME WITHOUT TIME ZONE", "TIME WITH TIME ZONE", "INTERVAL" };

			switch (DatabaseType)
			{
				case DatabaseType.PostgreSQL:
				// # POSTGRES TYPES = ["TIMESTAMP WITHOUT TIME ZONE", "TIMESTAMP WITH TIME ZONE", "DATE", "TIME WITHOUT TIME ZONE", "TIME WITH TIME ZONE", "INTERVAL"]

				case DatabaseType.SQLServer:
				case DatabaseType.MySQL:
					return dateTypes.Contains(colType.ToUpper());
				case DatabaseType.Snowflake:
					return SnowflakeDateTypes.Contains(colType);
			}

			return false;
        }

        protected bool IsCaseTyoStringType(string colType)
        {
			var castToStringTypes = new List<string>() { "XML", "USER-DEFINED" };

			switch (DatabaseType)
			{
				case DatabaseType.PostgreSQL:
				case DatabaseType.SQLServer:
				case DatabaseType.MySQL:
					return castToStringTypes.Contains(colType.ToUpper());
				case DatabaseType.Snowflake:
					return SnowflakeSemiStructuredTypes.Contains(colType);
			}

			return false;
        }

        protected virtual string GetSelectSql(int? count = null, int? skip = null)
        {
            var sql = string.Format("SELECT * FROM {0}", GetNodeAlias());

            if (count.HasValue && skip.HasValue)
            {
                sql += string.Format(" LIMIT {0:D},{1:D}", skip, count);
            }

            return sql;
        }

        internal virtual string GetColumnName(int colNumber)
        {
            return string.Format("{0}.Column_{1:D}", GetNodeAlias(), colNumber);
        }

        internal virtual string GetNodeAlias()
        {
            return string.Format("node_{0}", ClientId.Replace("-", "_"));
        }

        internal virtual string GetTableAlias()
        {
            return string.Format("table_{0}", ClientId.Replace("-", "_"));
        }

        public virtual IList<string> GetColumns()
        {
            throw new NotImplementedException("Derived classes should implement the GetColumns method");
        }

        public virtual IList<string> GetColumnTypes()
        {
            throw new NotImplementedException("Derived classes should implement the GetColumnTypes method");
        }

        private static string BuildWithSql(IEnumerable<NodeBase> orderedUpstreamDependencies)
        {
            var query = new StringBuilder("WITH ");
            var separator = "";

            foreach (var dependency in orderedUpstreamDependencies)
            {
                query.AppendFormat("{0}{1} AS ({2})", separator, dependency.GetNodeAlias(), dependency.GetQuerySql());
                separator = ",";
            }
            return query.ToString();
        }

        internal virtual void FetchOrderedDependencies(IList<NodeBase> dependencies)
        {
            if (dependencies.Contains(this))
            {
                dependencies.Remove(this);
            }
            
            dependencies.Insert(0, this);
        }

        public string GetFetchDataQuery(int? startRow = null, int? rowCount = null)
        {
            var query = new StringBuilder();

            if (DatabaseType == DatabaseType.MySQL)
            {
                // The ORDER BY goes on the outer query: inside the derived table MySQL may
                // ignore it. GetQuerySql runs first, as some nodes set their sort columns there.
                var paged = startRow.HasValue && rowCount.HasValue;
                var columns = GetSelectColumns();
                var body = GetQuerySql();
                query.AppendFormat("SELECT {0} FROM ({1}) AS results ORDER BY {2}",
                    columns,
                    body,
                    GetSortColumns("results", tieBreakers: paged));

                if (paged)
                {
                    query.AppendFormat(" LIMIT {0:D}, {1:D}", startRow, rowCount);
                }
            }
            else if (DatabaseType == DatabaseType.Snowflake)
            {
                // One CTE per node, like SQL Server / PostgreSQL, but paged with LIMIT/OFFSET.
                // The ORDER BY terms are qualified with the node's alias so an output column
                // named like "COLUMN_1" (unquoted Column_1 folds to that) can't capture them.
                // node_x / Column_n are unquoted everywhere, so they all fold to UPPER alike.
                var paged = startRow.HasValue && rowCount.HasValue;
                IList<NodeBase> nodes = new List<NodeBase>();
                FetchOrderedDependencies(nodes);
                query.Append(BuildWithSql(nodes));
                query.AppendFormat("SELECT {0} FROM {1} ORDER BY {2}",
                    GetSelectColumns(),
                    GetNodeAlias(),
                    GetSortColumns(GetNodeAlias(), tieBreakers: paged));

                if (paged)
                {
                    query.AppendFormat(" LIMIT {0} OFFSET {1}",
                        SqlDialect.Integer(rowCount.Value), SqlDialect.Integer(startRow.Value));
                }
            }
            else if (DatabaseType == DatabaseType.SQLServer || DatabaseType == DatabaseType.PostgreSQL)
            {
                IList<NodeBase> nodes = new List<NodeBase>();
                FetchOrderedDependencies(nodes);
                query.Append(BuildWithSql(nodes));

                if (startRow.HasValue && rowCount.HasValue)
                {
                    // In order for this to work, we will need a ROW_NUMBER column in the CTE, which we
                    // don"t select in the following query but which we use in a "WHERE row_num BETWEEN x AND y"
                    // clause. To make this work we"ll need all nodes to have a default sort column which
                    // we put into the ROW_NUMBER"s ORDER BY clause. The Sort node would then override that sort
                    // column with the user selected column
                    //
                    // Keep ROW_NUMBER here rather than LIMIT / OFFSET. LIMIT makes PostgreSQL sort only
                    // the top rows, faster for the first page, but it then orders tied rows differently
                    // for each page: rows repeat on one page and never appear on another. The tie-breakers
                    // prevent that only while the rows differ in a column that can be ordered by.
                    //
                    // The final ORDER BY is qualified: with every column in it, an output column named
                    // like "Column_1" would otherwise capture a term (or make it ambiguous).

                    query.AppendFormat(",{0}_with_row_num AS (SELECT *, ROW_NUMBER() OVER (ORDER BY {1}) AS ROW_NUM FROM {2})",
                        GetNodeAlias(),
                        GetSortColumns(tieBreakers: true),
                        GetNodeAlias());

                    query.AppendFormat("SELECT {0} FROM {1}_with_row_num WHERE row_num BETWEEN {2:D} AND {3:D}",
                        GetSelectColumns(),
                        GetNodeAlias(),
                        startRow.Value + 1, startRow.Value + rowCount.Value);

                    query.AppendFormat(" ORDER BY {0}", GetSortColumns(GetNodeAlias() + "_with_row_num", tieBreakers: true));
				}
                else 
                {
                    query.AppendFormat("SELECT {0} FROM {1}",
                        GetSelectColumns(),
                        GetNodeAlias());    

                    query.AppendFormat(" ORDER BY {0}", GetSortColumns());
                }
            }

            return query.ToString();
        }

        /// <summary>
        /// SQL Server, PostgreSQL and Snowflake define each node as a CTE (<c>WITH node_x AS (...)</c>)
        /// and refer to it by alias; MySQL nests each input as an inline view.
        /// </summary>
        private bool UsesCtes =>
            DatabaseType == DatabaseType.SQLServer || DatabaseType == DatabaseType.PostgreSQL || DatabaseType == DatabaseType.Snowflake;

        public string GetCountQuerySql()
        {
            var query = new StringBuilder();
        
            if (UsesCtes)
            {
				IList<NodeBase> nodes = new List<NodeBase>();
				FetchOrderedDependencies(nodes);
				query.Append(BuildWithSql(nodes));
            }

            query.AppendFormat("SELECT COUNT(*) FROM ({0}) as {1}", GetQuerySql(), GetNodeAlias());

            return query.ToString();
		}

        internal string GetDependencySql()
        {
            if (UsesCtes)
            {
                return GetNodeAlias();
            }
            else 
            {
                return string.Format("({0}) AS {1}", GetQuerySql(), GetNodeAlias());
            }
        }
    }
}
