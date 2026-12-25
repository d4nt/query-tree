using System;
using System.Collections.Generic;
using System.Linq;

namespace QueryTree.Engine
{
    public enum JoinType
    {
        Inner,
        LeftOuter,
        RightOuter,
        FullOuter,
        Cross
    }
    
    public class JoinNode : DataProcessorNode, ICollapsibleQueryNode
    {
        private JoinType JoinType;
        private string Table1Column;
        private string Table2Column;

        public override string GetQuerySql()
        {
			var table1 = InputDict[Inputs[0]];
            var table1Cols = table1.GetColumns();
			var table2 = InputDict[Inputs[1]];
            var table2Cols = table2.GetColumns();

            var sql = "SELECT ";

            // Build the unified column list, aliasing each column as Column_1, Column_2 as we go.
            var colNum = 0;
            var separator = "";

            for (var sourceColNum = 0; sourceColNum < table1Cols.Count(); sourceColNum++)
            {
                if (table1 is ICollapsibleQueryNode)
                {
                    sql += string.Format("{0}{1} AS Column_{2:D}", separator, (table1 as ICollapsibleQueryNode).GetRawColumnName(sourceColNum), colNum);
                }
                else
                {
                    sql += string.Format("{0}{1} AS Column_{2:D}", separator, table1.GetColumnName(sourceColNum), colNum);
                }

                separator = ",";
                colNum += 1;
            }

            for (var sourceColNum = 0; sourceColNum < table2Cols.Count(); sourceColNum++)
            {
                if (table2 is DatabaseTableNode)
                {
                    sql += string.Format("{0}{1} AS Column_{2:D}", separator, (table2 as DatabaseTableNode).GetRawColumnName(sourceColNum), colNum);
                }
                else
                {
                    sql += string.Format("{0}{1} AS Column_{2:D}", separator, table2.GetColumnName(sourceColNum), colNum);
                }

                colNum += 1;
            }

            // Sort columns a Select further up left out: pass them on for the final ORDER BY.
            foreach (var key in GetRowOrder() ?? new List<SortKey>())
            {
                if (key.Hidden)
                {
                    sql += string.Format("{0}{1} AS {2}", separator, HiddenKeySource(key), key.ColumnName);
                }
            }

            if (IsUnionFullOuterJoin)
            {
                // MySQL has no FULL OUTER JOIN: emulate it as a LEFT join UNION ALL the right
                // rows that matched nothing on the left, each half with its own select list.
                // UNION ALL (not UNION) so duplicate rows survive, as they do in a native
                // FULL OUTER JOIN; the IS NULL keeps the matched rows (already in the left
                // half) out of the right half. The left ON column of a right row is NULL only
                // when it had no match, because NULL never satisfies the ON equality.
                var columns = sql.Substring("SELECT ".Length);
                return sql + BuildTableFrom(JoinType.LeftOuter)
                    + " UNION ALL SELECT " + columns + BuildTableFrom(JoinType.RightOuter)
                    + " WHERE " + Table1JoinColumnSql() + " IS NULL";
            }

            // Get the FROM xxx JOIN yyy ON xxx.col = yyy.col bit
            sql += GetTableFrom();
            return sql;
        }

        /// <summary>
        /// A MySQL full join is a UNION of two queries, so it can't be collapsed into a
        /// downstream query: <see cref="GetTableFrom"/> and <see cref="GetRawColumnName"/>
        /// then refer to this node's own result instead.
        /// </summary>
        private bool IsUnionFullOuterJoin =>
            JoinType == JoinType.FullOuter && DatabaseType == DatabaseType.MySQL;

        /// <summary>
        /// Two inputs, and (except for a cross join, which matches every row with every row
        /// and has no ON clause) both join columns present in them.
        /// </summary>
        public override bool IsConfigured()
        {
            var columns = GetColumns();
            return Inputs.Count == 2
                && columns.Count > 0
                && (JoinType == JoinType.Cross
                    || (columns.Contains(Table1Column) && columns.Contains(Table2Column)));
        }

        public override void UpdateSettings(Dictionary<string, object> settings)
        {
            base.UpdateSettings(settings);

            if (settings.ContainsKey("JoinType"))
            {
                JoinType = (JoinType)Enum.Parse(typeof(JoinType), (string)settings["JoinType"]);
            }

            if (settings.ContainsKey("Table1Column"))
            {
                Table1Column = (string)settings["Table1Column"];
            }

            if (settings.ContainsKey("Table2Column"))
            {
                Table2Column = (string)settings["Table2Column"];
            }
        }

        public override IList<string> GetColumns()
        {
            if (Inputs.All(i => InputDict.ContainsKey(i)))
            {
                var input1 = InputDict[Inputs[0]];
                var input2 = InputDict[Inputs[1]];

                var result = new List<string>();
                result.AddRange(input1.GetColumns().Select(c => c));
                result.AddRange(input2.GetColumns().Select(c => c));

                return result;
            }
            else
            {
                return new List<string>();
            }
		}

        /// <summary>
        /// The first input's order (its columns come first, at the same positions), else the
        /// second input's, shifted past the first input's columns. Ties keep no particular order.
        /// </summary>
        internal override IList<SortKey> GetRowOrder()
        {
            var left = InputRowOrder(0);
            if (left != null)
            {
                return left;
            }

            var right = InputRowOrder(1);
            if (right == null)
            {
                return null;
            }

            var offset = InputDict[Inputs[0]].GetColumns().Count;
            // Hidden keys aren't among the output columns, so they don't move.
            return right.Select(k => k.Hidden ? k : k with { ColumnIndex = k.ColumnIndex + offset }).ToList();
        }

        /// <summary>
        /// The input column behind one of this join's hidden sort keys, as seen in its FROM clause.
        /// Only one input's order is used (<see cref="GetRowOrder"/>), so its key numbers are kept.
        /// Like the columns, only the first input may be a collapsed join.
        /// </summary>
        private string HiddenKeySource(SortKey key)
        {
            return InputRowOrder(0) != null
                ? InputDict[Inputs[0]].GetRawSortKeyName(key)
                : string.Format("{0}.{1}", InputDict[Inputs[1]].GetNodeAlias(), key.ColumnName);
        }

        internal override string GetRawSortKeyName(SortKey key)
        {
            if (IsUnionFullOuterJoin)
            {
                return base.GetRawSortKeyName(key);
            }

            return key.Hidden ? HiddenKeySource(key) : GetRawColumnName(key.ColumnIndex);
        }

        internal override TieBreak GetTieBreak(int column)
        {
            var offset = InputDict[Inputs[0]].GetColumns().Count;
            return column < offset ? GetInputTieBreak(0, column) : GetInputTieBreak(1, column - offset);
        }

        public override IList<string> GetColumnTypes()
        {
            if (Inputs.All(i => InputDict.ContainsKey(i)))
            {
                var input1 = InputDict[Inputs[0]];
                var input2 = InputDict[Inputs[1]];

                var result = new List<string>();
                result.AddRange(input1.GetColumnTypes().Select(c => c));
                result.AddRange(input2.GetColumnTypes().Select(c => c));
                return result;
            }
            else
            {
                return new List<string>();
            }
        }

		/// <summary>
		/// If this join's inputs are themselves data tables or joins, delegates
        /// to them. Otherwise call the default implementation.
		/// </summary>
		/// <returns>The raw column name.</returns>
		/// <param name="colNumber">Col number.</param>
		public string GetRawColumnName(int colNumber)
        {
            if (IsUnionFullOuterJoin)
            {
                return GetColumnName(colNumber);
            }

			var input1 = InputDict[Inputs[0]];
			var input2 = InputDict[Inputs[1]];

            if (colNumber < input1.GetColumns().Count)
            {
                if (input1 is ICollapsibleQueryNode)
                {
                    return (input1 as ICollapsibleQueryNode).GetRawColumnName(colNumber);
                }
                else
                {
                    return input1.GetColumnName(colNumber);
                }
            }
            else
            {
                if (input2 is DatabaseTableNode)
                {
                    return (input2 as DatabaseTableNode).GetRawColumnName(colNumber - input1.GetColumns().Count);
                }
                else
                {
                    return input2.GetColumnName(colNumber - input1.GetColumns().Count);
                }   
            }
        }

		/// <summary>
		/// Build the FROM xxx JOIN yyy ON xxx.col = yyy.col part of the JOIN 
        /// query.
        /// 
        /// If the inputs are themselves data tables or other joins, collapses 
        /// the query without using CTEs or inline views(in MySQL).
        /// </summary>
        /// <returns>The table from.</returns>
		public string GetTableFrom()
        {
            if (IsUnionFullOuterJoin)
            {
                return string.Format(" FROM {0} ", GetDependencySql());
            }

            return BuildTableFrom(JoinType);
        }

        /// <summary>
        /// The left-hand (first input's) column of the ON clause, as it appears in the
        /// collapsed FROM clause: already quoted by the input's own column helpers.
        /// </summary>
        private string Table1JoinColumnSql()
        {
            var table1 = InputDict[Inputs[0]];
            var x = table1.GetColumns().IndexOf(Table1Column);

            return table1 is ICollapsibleQueryNode collapsible
                ? collapsible.GetRawColumnName(x)
                : table1.GetColumnName(x);
        }

        private string BuildTableFrom(JoinType joinType)
        {
            string sql;
            string joiningCol;
            string table2FromClause;

			var table1 = InputDict[Inputs[0]];
            var table2 = InputDict[Inputs[1]];

            if (table1 is ICollapsibleQueryNode)
            {
                sql = (table1 as ICollapsibleQueryNode).GetTableFrom();

                // A collapsed join's FROM clause ends with its ON column (or CROSS JOIN table)
                // with no trailing space: without one the next keyword would be glued to it
                // ("table_dINNER JOIN").
                if (!sql.EndsWith(" "))
                {
                    sql += " ";
                }
            }
            else
            {
                sql = string.Format(" FROM {0} ", table1.GetDependencySql());
            }

            if (table2 is DatabaseTableNode)
            {
                table2FromClause = string.Format("{0} AS {1}", (table2 as DatabaseTableNode).GetDatabaseTable(), table2.GetTableAlias());
            }
            else
            {
                table2FromClause = table2.GetDependencySql();
            }

            if (joinType == JoinType.Cross)
            {
                // Every row of the first input with every row of the second: no ON clause, so
                // the join columns aren't needed (the SPA saves none; reports saved by the old
                // jQuery builder may still carry stale ones, which are ignored).
                return sql + string.Format("CROSS JOIN {0}", table2FromClause);
            }

            var y = table2.GetColumns().IndexOf(Table2Column);
            joiningCol = string.Format("ON {0} = ", Table1JoinColumnSql());
            joiningCol += table2 is DatabaseTableNode table2Table
                ? table2Table.GetRawColumnName(y)
                : table2.GetColumnName(y);

            switch (joinType)
            {
                case JoinType.Inner:
                    sql += string.Format("INNER JOIN {0} {1}", table2FromClause, joiningCol);
                    break;
                case JoinType.LeftOuter:
                    sql += string.Format("LEFT OUTER JOIN {0} {1}", table2FromClause, joiningCol);
                    break;
                case JoinType.RightOuter:
                    sql += string.Format("RIGHT OUTER JOIN {0} {1}", table2FromClause, joiningCol);
                    break;
                case JoinType.FullOuter:
                    // SQL Server and PostgreSQL only: MySQL full joins are built by GetQuerySql
                    // (previously a "... UNION FROM ..." with no second select list was emitted
                    // here for every dialect, which isn't valid SQL).
                    sql += string.Format("FULL OUTER JOIN {0} {1}", table2FromClause, joiningCol);
                    break;
            }

            return sql;
        }
    }
}
