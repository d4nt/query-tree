using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QueryTree.Engine
{
    /// <summary>
    /// A box plot: one row per value of the horizontal axis column, with the minimum, lower
    /// quartile, median, upper quartile and maximum of one column of numbers. The database works
    /// them out over every input row, so they don't depend on how many rows the page loads.
    /// <para>
    /// Every dialect gives what PostgreSQL's <c>percentile_cont</c> does: NULLs are ignored, a
    /// quartile that falls between two values is interpolated linearly, and a group without values
    /// gives NULL. The middle line is therefore the same as Summarize's Median. PostgreSQL and
    /// Snowflake have it as an aggregate, SQL Server only as a window function, and MySQL (8.0 or
    /// later) not at all, so there it is written with ROW_NUMBER() and COUNT() OVER.
    /// </para>
    /// </summary>
    public class BoxPlotNode : DataProcessorNode
    {
        /// <summary>The definition's node <c>Type</c>.</summary>
        internal const string TypeName = "Box Plot";

        /// <summary>The calculated columns, in order after the axis. The client builds the same names.</summary>
        private static readonly string[] Calculations = { "Minimum", "Lower quartile", "Median", "Upper quartile", "Maximum" };

        private string HorizontalAxis;
        private IList<int> DataSeriesColumnIndexes = new List<int>();

        public override void UpdateSettings(Dictionary<string, object> settings)
        {
            base.UpdateSettings(settings);

            if (settings.TryGetValue("HorizontalAxis", out var axis))
            {
                HorizontalAxis = (string)axis;
            }

            if (settings.TryGetValue("DataSeriesColumnIndexes", out var series) && series != null)
            {
                DataSeriesColumnIndexes = EngineJson.Deserialize<List<int>>(series.ToString());
            }
        }

        /// <summary>The axis column's position in the input, or -1.</summary>
        private int GetAxisIndex(IList<string> inputCols) => HorizontalAxis == null ? -1 : inputCols.IndexOf(HorizontalAxis);

        /// <summary>The position in the input of the column to summarize (a box plot has one), or -1.</summary>
        private int GetValueIndex(IList<string> inputCols)
        {
            var index = DataSeriesColumnIndexes.Count > 0 ? DataSeriesColumnIndexes[0] : -1;
            return index < inputCols.Count ? index : -1;
        }

        public override bool IsConfigured()
        {
            var inputCols = base.GetColumns();
            return Inputs.Count == 1 && GetAxisIndex(inputCols) >= 0 && GetValueIndex(inputCols) >= 0;
        }

        public override IList<string> GetColumns()
        {
            var columns = new List<string>();
            var inputCols = base.GetColumns();

            if (GetAxisIndex(inputCols) >= 0)
            {
                columns.Add(HorizontalAxis);
            }

            var value = GetValueIndex(inputCols);
            if (value >= 0)
            {
                columns.AddRange(Calculations.Select(c => c + " " + inputCols[value]));
            }

            return columns;
        }

        public override IList<string> GetColumnTypes()
        {
            var types = new List<string>();
            var inputCols = base.GetColumns();

            var axis = GetAxisIndex(inputCols);
            if (axis >= 0)
            {
                types.Add(base.GetColumnTypes()[axis]);
            }

            if (GetValueIndex(inputCols) >= 0)
            {
                types.AddRange(Calculations.Select(_ => "double"));
            }

            return types;
        }

        /// <summary>
        /// The axis column is the input's; one that the input doesn't offer (Extract's) is judged by
        /// its type, as grouping has computed it already. The rest are numbers.
        /// </summary>
        internal override TieBreak GetTieBreak(int column)
        {
            if (column > 0)
            {
                return TieBreak.Value;
            }

            var tieBreak = GetInputTieBreak(0, GetAxisIndex(base.GetColumns()));
            return tieBreak == TieBreak.None ? TieBreakForType(GetColumnTypes()[0]) : tieBreak;
        }

        public override string GetQuerySql()
        {
            var input = InputDict[Inputs[0]];
            var inputCols = input.GetColumns();
            var axisIndex = GetAxisIndex(inputCols);
            var valueIndex = GetValueIndex(inputCols);

            if (axisIndex < 0 || valueIndex < 0)
            {
                throw new QueryDefinitionException("The box plot needs a horizontal axis column and a column of numbers from its input.");
            }

            var valueType = input.GetColumnTypes()[valueIndex];
            EnsureColumnIsNumeric("A box plot", inputCols[valueIndex], valueType);

            var axis = string.Format("Column_{0:D}", axisIndex);
            var value = GetNumberValueSql(valueIndex, valueType);
            string from = input.GetDependencySql();
            string minimum, maximum;
            IEnumerable<string> quartiles;

            switch (DatabaseType)
            {
                case DatabaseType.PostgreSQL:
                case DatabaseType.Snowflake:
                    minimum = string.Format("MIN({0})", value);
                    quartiles = Quarters.Select(q => string.Format("{0} WITHIN GROUP (ORDER BY {1})", PercentileCont(q), value));
                    maximum = string.Format("MAX({0})", value);
                    break;

                case DatabaseType.SQLServer:
                    // PERCENTILE_CONT is only a window function here: it repeats the group's quartile
                    // on each of its rows, so any one of them (MIN) is the group's.
                    from = string.Format("(SELECT {0},{1} AS box_value,{2} FROM {3}) AS {4}",
                        axis, value,
                        string.Join(",", Quarters.Select(q => string.Format(
                            "{0} WITHIN GROUP (ORDER BY {1}) OVER (PARTITION BY {2}) AS box_quartile_{3:D}", PercentileCont(q), value, axis, q))),
                        from, GetTableAlias());
                    minimum = "MIN(box_value)";
                    quartiles = Quarters.Select(q => string.Format("MIN(box_quartile_{0:D})", q));
                    maximum = "MAX(box_value)";
                    break;

                default:
                    from = string.Format(
                        "(SELECT {0},{1} AS box_value,ROW_NUMBER() OVER (PARTITION BY {0} ORDER BY CASE WHEN {1} IS NULL THEN 1 ELSE 0 END,{1}) AS box_row," +
                        "COUNT({1}) OVER (PARTITION BY {0}) AS box_count FROM {2}) AS {3}",
                        axis, value, from, GetTableAlias());
                    minimum = "MIN(box_value)";
                    quartiles = Quarters.Select(InterpolatedQuartile);
                    maximum = "MAX(box_value)";
                    break;
            }

            var columns = new[] { axis, minimum }.Concat(quartiles).Append(maximum)
                .Select((sql, i) => string.Format("{0} AS Column_{1:D}", sql, i));

            return string.Format("SELECT {0} FROM {1} GROUP BY {2}", string.Join(",", columns), from, axis);
        }

        /// <summary>The quartiles, in quarters: a quarter, half and three quarters of the way.</summary>
        private static readonly int[] Quarters = { 1, 2, 3 };

        private static string PercentileCont(int quarter) =>
            string.Format("PERCENTILE_CONT({0})", (quarter * 0.25m).ToString(CultureInfo.InvariantCulture));

        /// <summary>
        /// PERCENTILE_CONT for MySQL. With n values (NULLs are numbered last and not counted) quarter q
        /// is at row 1 + q(n - 1)/4, i.e. p/4 with p = q*n + 4 - q. The whole part of p/4 is the row
        /// below, and the rest (0 to 3 quarters) is the weight of the row above; the row below has the
        /// remainder. All integers and never negative (ROW_NUMBER() is unsigned, so a difference below
        /// zero would be an error), and exact for DECIMAL columns. Without values both rows are NULL
        /// or don't exist, and so is their sum.
        /// </summary>
        private static string InterpolatedQuartile(int quarter)
        {
            var position = string.Format("(box_count * {0:D} + {1:D})", quarter, 4 - quarter);
            return string.Format(
                "SUM(CASE box_row WHEN {0} DIV 4 THEN box_value * (0.25 * (4 - {0} % 4)) WHEN {0} DIV 4 + 1 THEN box_value * (0.25 * ({0} % 4)) END)",
                position);
        }
    }
}
