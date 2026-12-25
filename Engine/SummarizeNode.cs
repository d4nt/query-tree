using System;
using System.Text.Json;
using System.Linq;
using System.Collections.Generic;

namespace QueryTree.Engine
{
    public enum AggregationFunction
    {
        Count = 1,
        Total,
        Minimum,
        Maximum,
        Average,
        Median
    }

    public enum GroupByFunction
    {
        Date = 1,
        Month,
        Year
    }

    public class SummarizeNode : DataProcessorNode
    {
        private IList<int> GroupByColumnIndexes;
        private IList<int> AggColumnIndexes;
        private IList<GroupByFunction?> GroupByFunctions;
        private IList<AggregationFunction> AggFunctions;

        public override void UpdateSettings(Dictionary<string, object> settings)
        {
            base.UpdateSettings(settings);
            if (settings.ContainsKey("GroupByColumnIndexes"))
            {
                GroupByColumnIndexes = EngineJson.Deserialize<List<int>>(settings["GroupByColumnIndexes"].ToString());
            }
            else
            {
                GroupByColumnIndexes = new List<int>();
            }

            if (settings.ContainsKey("GroupByFunctions"))
            {
                GroupByFunctions = EngineJson.Deserialize<List<GroupByFunction?>>(settings["GroupByFunctions"].ToString());
            }
            else
            {
                GroupByFunctions = new List<GroupByFunction?>();
            }

            if (settings.ContainsKey("AggFunctions"))
            {
                AggFunctions = EngineJson.Deserialize<List<AggregationFunction>>(settings["AggFunctions"].ToString());
            }

            if (settings.ContainsKey("AggColumnIndexes"))
            {
                AggColumnIndexes = EngineJson.Deserialize<List<int>>(settings["AggColumnIndexes"].ToString());
            }
        }

        public override bool IsConfigured()
        {
            return Inputs.Count == 1
                && AggFunctions.Count > 0
                && (AggFunctions.All(f => f == AggregationFunction.Count) || AggColumnIndexes.Count > 0);
        }

        private string GetAggFunctionUIText(string columnName, AggregationFunction aggFunction)
        {
            switch (aggFunction)
            {
                case AggregationFunction.Count:
                    return "Count";
                case AggregationFunction.Total:
                    return "Total " + columnName;
                case AggregationFunction.Minimum:
                    return "Minimum " + columnName;
                case AggregationFunction.Maximum:
                    return "Maximum " + columnName;
                case AggregationFunction.Average:
                    return "Average " + columnName;
                case AggregationFunction.Median:
                    return "Median " + columnName;
                default:
                    return columnName;
            }
        }

        private string GetGroupByFunctionUIText(string columnName, GroupByFunction? groupByFunction)
        {
            if (groupByFunction != null)
            {
                if (groupByFunction == GroupByFunction.Month)
                {
                    return columnName + " Month";
                }
                else if (groupByFunction == GroupByFunction.Year)
                {
                    return columnName + " Year";
                }
            }

            return columnName;
        }

        // Types whose SQL Server AVG already keeps the fraction (and cannot overflow like bigint).
        // Anything else, including the "double" a Summarize reports for its own outputs (a Count
        // or a Sum of an int is still an int in SQL Server), is averaged as FLOAT.
        private static bool KeepsFractionInAverage(string columnType)
        {
            switch (columnType.ToUpperInvariant())
            {
                case "DECIMAL": case "NUMERIC": case "MONEY": case "SMALLMONEY": case "FLOAT": case "REAL":
                    return true;
                default:
                    return false;
            }
        }

        public string GetAggStr(int columnIndex, AggregationFunction aggFunction, string columnType = null)
        {
            switch (aggFunction)
            {
                case AggregationFunction.Count:
                    return "COUNT(*)";
                case AggregationFunction.Total:
                    return string.Format("SUM(Column_{0:D})", columnIndex);
                case AggregationFunction.Minimum:
                    return string.Format("MIN(Column_{0:D})", columnIndex);
                case AggregationFunction.Maximum:
                    return string.Format("MAX(Column_{0:D})", columnIndex);
                case AggregationFunction.Average:
                    // SQL Server's AVG of an integer column is integer division (2.5 -> 2), and
                    // AVG over bigint can overflow; averaging as FLOAT keeps the fraction.
                    if (DatabaseType == DatabaseType.SQLServer && columnType != null && !KeepsFractionInAverage(columnType) && !IsTextType(columnType))
                    {
                        return string.Format("AVG(CAST(Column_{0:D} AS FLOAT))", columnIndex);
                    }
                    return string.Format("AVG(Column_{0:D})", columnIndex);
                case AggregationFunction.Median:
                    // Not a plain aggregate on SQL Server or MySQL: it needs window columns
                    // over the input, so GetQuerySql writes it.
                    throw new InvalidOperationException("Median is written by GetQuerySql, not GetAggStr.");
                default:
                    return string.Format("Column_{0:D}", columnIndex);
            }
        }

        private string GetGroupByStr(int columnIndex, GroupByFunction groupByFunction)
        {
            // SQL Server, MySQL and Snowflake have MONTH()/YEAR(); PostgreSQL only has EXTRACT
            // (previously grouping by month/year failed there: "function month(date) does not exist").
            if (groupByFunction == GroupByFunction.Month)
            {
                return DatabaseType == DatabaseType.PostgreSQL
                    ? string.Format("CAST(EXTRACT(MONTH FROM Column_{0:D}) AS INTEGER)", columnIndex)
                    : string.Format("Month(Column_{0:D})", columnIndex);
            }
            else if (groupByFunction == GroupByFunction.Year)
            {
                return DatabaseType == DatabaseType.PostgreSQL
                    ? string.Format("CAST(EXTRACT(YEAR FROM Column_{0:D}) AS INTEGER)", columnIndex)
                    : string.Format("Year(Column_{0:D})", columnIndex);
            }
            else
            {
                return string.Format("Column_{0:D}", columnIndex);
            }
        }

        private string GetGroupByType(string columnType, GroupByFunction groupByFunction)
        {
            if (groupByFunction == GroupByFunction.Month || groupByFunction == GroupByFunction.Year)
            {
                return "int";
            }
            else
            {
                return columnType;
			}
        }

        public override IList<string> GetColumns()
        {
            var columns = new List<string>();

            if (Inputs.Count > 0)
            {
                var input1 = InputDict[Inputs[0]];
                var input1Cols = input1.GetColumns();

                for (var i = 0; i < GroupByColumnIndexes.Count; i++)
                {
                    var columnName = input1Cols[GroupByColumnIndexes[i]];

                    if (i < GroupByFunctions.Count)
                    {
                        columns.Add(GetGroupByFunctionUIText(columnName, GroupByFunctions[i]));
                    }
                }

                for (int i = 0; i < AggFunctions.Count; i++)
                {
                    string columnName = AggFunctions[i] != AggregationFunction.Count
                        ? input1Cols[AggColumnIndexes[i]]
                        : null;

                    if (i < AggFunctions.Count)
                    {
                        columns.Add(GetAggFunctionUIText(columnName, AggFunctions[i]));
                    }
                }
            }

            return columns;
        }
		
        public override IList<string> GetColumnTypes()
        {
            var colTypes = new List<string>();

            var input1 = InputDict[Inputs[0]];
            var input1ColTypes = input1.GetColumnTypes();

            for (var i = 0; i < GroupByColumnIndexes.Count; i++)
            {
                GroupByFunction groupByFunction = GroupByFunction.Date;

                if (i < GroupByFunctions.Count && GroupByFunctions[i].HasValue)
                {
                    groupByFunction = GroupByFunctions[i].Value;
                }

                var colIndex = GroupByColumnIndexes[i];

                if (colIndex < input1ColTypes.Count)
                {
                    var colType = GetGroupByType(input1ColTypes[colIndex], groupByFunction);
                    colTypes.Add(colType);
                }
            }

            for (var i = 0; i < AggColumnIndexes.Count; i++)
            {
                colTypes.Add("double");
            }

            return colTypes;
        }

        /// <summary>
        /// The group-by columns come first: a month or year is a number, any other is the input's
        /// column. Then the calculations: a minimum or maximum is a value of the input's column, the
        /// others are numbers. A group-by column that the input doesn't offer (Extract's, which it
        /// would have to compute for every row) is judged by its type: grouping has computed it already.
        /// </summary>
        internal override TieBreak GetTieBreak(int column)
        {
            if (column >= GroupByColumnIndexes.Count)
            {
                var i = column - GroupByColumnIndexes.Count;
                return AggFunctions[i] == AggregationFunction.Minimum || AggFunctions[i] == AggregationFunction.Maximum
                    ? GetInputTieBreak(0, AggColumnIndexes[i])
                    : TieBreak.Value;
            }

            var function = column < GroupByFunctions.Count ? GroupByFunctions[column] : null;
            if (function == GroupByFunction.Month || function == GroupByFunction.Year)
            {
                return TieBreak.Value;
            }

            var tieBreak = GetInputTieBreak(0, GroupByColumnIndexes[column]);
            var types = GetColumnTypes();
            return tieBreak == TieBreak.None && column < types.Count ? TieBreakForType(types[column]) : tieBreak;
        }

        /// <summary>
        /// Median is a number-only calculation. A column whose type is known not to hold numbers
        /// (text, dates, booleans) is refused with a clear message instead of a database error
        /// (PostgreSQL has no percentile_cont over text; MySQL would silently average converted
        /// strings). Unknown types are left to the database.
        /// </summary>
        private void EnsureMedianColumnIsNumeric(string columnName, string columnType)
        {
            if (columnType == null || IsNumberType(columnType)) return;

            if (IsTextType(columnType) || IsDateType(columnType) || IsBoolType(columnType))
            {
                throw new QueryDefinitionException(string.Format(
                    "Median needs a column of numbers, but '{0}' is {1}. Choose a number column, or use Count, Minimum or Maximum.",
                    columnName, columnType));
            }
        }

        /// <summary>
        /// The value a median is taken over, as a floating-point number so an even count averages
        /// the two middle values without integer truncation or overflow (PostgreSQL's
        /// percentile_cont works in double precision; the other dialects match it).
        /// </summary>
        private string GetMedianValueSql(int columnIndex, string columnType)
        {
            var column = string.Format("Column_{0:D}", columnIndex);
            switch (DatabaseType)
            {
                case DatabaseType.PostgreSQL:
                    // money has no direct cast to double precision
                    return string.Equals(columnType, "money", StringComparison.OrdinalIgnoreCase)
                        ? string.Format("CAST(CAST({0} AS NUMERIC) AS DOUBLE PRECISION)", column)
                        : string.Format("CAST({0} AS DOUBLE PRECISION)", column);
                case DatabaseType.SQLServer:
                case DatabaseType.Snowflake:
                    return string.Format("CAST({0} AS FLOAT)", column);
                default:
                    // MySQL's AVG never truncates (integers and decimals average to an exact
                    // DECIMAL, floats to DOUBLE), and CAST(... AS DOUBLE) needs 8.0.17.
                    return column;
            }
        }

        public override string GetQuerySql()
        {
            var input1 = InputDict[Inputs[0]];
            var inputColumns = input1.GetColumns();
            var inputColumnTypes = input1.GetColumnTypes();
            var selectCols = new List<string>();
            var groupByCols = new List<string>();

            for (var i = 0; i < GroupByColumnIndexes.Count; i++)
            {
                GroupByFunction groupByFunction = GroupByFunction.Date;

                if (i < GroupByFunctions.Count && GroupByFunctions[i].HasValue)
                {
                    groupByFunction = GroupByFunctions[i].Value;
                }

                var groupByStr = GetGroupByStr(GroupByColumnIndexes[i], groupByFunction);

                selectCols.Add(string.Format("{0} AS Column_{1:D}", groupByStr, selectCols.Count));

                groupByCols.Add(groupByStr);
            }

            // SQL Server and MySQL have no median aggregate. Each median there gets two window
            // columns over the input: the value's position among the group's non-NULL values
            // (NULLs sort last) and how many non-NULL values the group has. The median is then
            // the average of the value(s) whose position p satisfies n <= 2p <= n + 2: the middle
            // one for an odd n, the two middle ones for an even n, none (NULL) for n = 0.
            var windowCols = new List<string>();
            var partition = groupByCols.Count > 0
                ? "PARTITION BY " + String.Join(",", groupByCols)
                : "";

            for (var i = 0; i < AggFunctions.Count; i++)
            {
                AggregationFunction aggFunction = AggFunctions[i];
                var columnIndex = aggFunction != AggregationFunction.Count ? AggColumnIndexes[i] : 0;
                string aggStr;

                if (aggFunction == AggregationFunction.Median)
                {
                    var columnType = columnIndex >= 0 && columnIndex < inputColumnTypes.Count ? inputColumnTypes[columnIndex] : null;
                    var columnName = columnIndex >= 0 && columnIndex < inputColumns.Count ? inputColumns[columnIndex] : null;
                    EnsureMedianColumnIsNumeric(columnName, columnType);

                    var value = GetMedianValueSql(columnIndex, columnType);

                    if (DatabaseType == DatabaseType.PostgreSQL)
                    {
                        aggStr = string.Format("percentile_cont(0.5) WITHIN GROUP (ORDER BY {0})", value);
                    }
                    else if (DatabaseType == DatabaseType.Snowflake)
                    {
                        // Snowflake has a MEDIAN aggregate (NULLs ignored; NULL for no values).
                        aggStr = string.Format("MEDIAN({0})", value);
                    }
                    else
                    {
                        var m = windowCols.Count / 2;
                        windowCols.Add(string.Format(
                            "ROW_NUMBER() OVER ({0}ORDER BY CASE WHEN Column_{1:D} IS NULL THEN 1 ELSE 0 END,Column_{1:D}) AS median_row_{2:D}",
                            partition.Length > 0 ? partition + " " : "", columnIndex, m));
                        windowCols.Add(string.Format(
                            "COUNT(Column_{0:D}) OVER ({1}) AS median_count_{2:D}",
                            columnIndex, partition, m));
                        aggStr = string.Format(
                            "AVG(CASE WHEN median_row_{0:D} * 2 BETWEEN median_count_{0:D} AND median_count_{0:D} + 2 THEN {1} END)",
                            m, value);
                    }
                }
                else
                {
                    var aggType = aggFunction == AggregationFunction.Average && columnIndex >= 0 && columnIndex < inputColumnTypes.Count
                        ? inputColumnTypes[columnIndex] : null;
                    aggStr = GetAggStr(columnIndex, aggFunction, aggType);
                }

                selectCols.Add(string.Format("{0} AS Column_{1:D}", aggStr, selectCols.Count));
            }

            var from = input1.GetDependencySql();
            if (windowCols.Count > 0)
            {
                // The input's columns pass through unchanged (so the group-by expressions and
                // other aggregates still apply), plus the median window columns. The input SQL,
                // and so any bind parameter in it, appears once.
                from = string.Format("(SELECT {0}.*,{1} FROM {2}) AS {3}",
                    input1.GetNodeAlias(), String.Join(",", windowCols), from, GetTableAlias());
            }

            var sql = string.Format("SELECT {0} FROM {1}", String.Join(",", selectCols), from);

            if (GroupByColumnIndexes.Count > 0)
            {
                sql += string.Format(" GROUP BY {0}", String.Join(",", groupByCols));
            }

            return sql;
        }
    }
}
