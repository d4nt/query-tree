using System;
using System.Text.Json;
using System.Collections.Generic;
using System.Linq;

namespace QueryTree.Engine
{
    /// <summary>
    /// A chart: the horizontal axis column, then the data series, then (scatter charts only) the
    /// column that colours the points. Settings that only affect drawing, such as an area chart's
    /// <c>Stacked</c>, are the client's and are ignored here.
    /// </summary>
    public class GraphNode : DataProcessorNode
    {
        private const string LineChart = "Line Chart";
        private const string AreaChart = "Area Chart";
        private const string ScatterChart = "Scatter Chart";

        private static readonly HashSet<string> ChartTypes = new HashSet<string> { "Bar Chart", LineChart, "Pie Chart", AreaChart, ScatterChart };

        private string HorizontalAxis;
        private string Values1;
        private IList<int> DataSeriesColumnIndexes;
        private int? ColorColumnIndex;
        private string NodeType;

        /// <summary>Whether a definition's node <c>Type</c> is one of the charts.</summary>
        internal static bool IsChartType(string type) => ChartTypes.Contains(type);

        public override void UpdateSettings(Dictionary<string, object> settings)
        {
            base.UpdateSettings(settings);

            if (settings.ContainsKey("HorizontalAxis"))
            {
                HorizontalAxis = (string)settings["HorizontalAxis"];
            }
                
            if (settings.ContainsKey("Values1"))
            {
                Values1 = (string)settings["Values1"];
            }

            if (settings.ContainsKey("DataSeriesColumnIndexes"))
            {
                DataSeriesColumnIndexes = EngineJson.Deserialize<List<int>>(settings["DataSeriesColumnIndexes"].ToString());
            }

            if (settings.ContainsKey("ColorColumnIndex") && settings["ColorColumnIndex"] != null)
            {
                ColorColumnIndex = Convert.ToInt32(settings["ColorColumnIndex"]);
            }

            if (settings.ContainsKey("Type"))
            {
                NodeType = (string)settings["Type"];
            }
        }

        /// <summary>
        /// Input positions of the output columns after the axis: the series, then a scatter chart's
        /// colour column. Positions past the end of the input (its columns changed) are left out.
        /// </summary>
        private List<int> GetPlottedColumnIndexes(IList<string> inputCols)
        {
            if (DataSeriesColumnIndexes.Count == 0 && Values1 != null && inputCols.Contains(Values1))
            {
                DataSeriesColumnIndexes = new List<int> { inputCols.IndexOf(Values1) };
            }

            var indexes = DataSeriesColumnIndexes.Where(i => i < inputCols.Count).ToList();
            if (NodeType == ScatterChart && ColorColumnIndex >= 0 && ColorColumnIndex < inputCols.Count)
            {
                indexes.Add(ColorColumnIndex.Value);
            }
            return indexes;
        }

        public override IList<string> GetColumns()
        {
            var newCols = new List<string>();

            if (InputDict.Count > 0)
            {
                var inputCols = InputDict[Inputs[0]].GetColumns();

                if (HorizontalAxis != null && inputCols.Contains(HorizontalAxis))
                {
                    newCols.Add(HorizontalAxis);
                }

                newCols.AddRange(GetPlottedColumnIndexes(inputCols).Select(i => inputCols[i]));
            }

            return newCols;
        }

        public override IList<string> GetColumnTypes()
        {
            var newColTypes = new List<string>();

            if (InputDict.Count > 0)
            {
                var input1 = InputDict[Inputs[0]];
                var inputCols = input1.GetColumns();
                var inputColTypes = input1.GetColumnTypes();

                if (HorizontalAxis != null && inputCols.Contains(HorizontalAxis))
                {
                    newColTypes.Add(inputColTypes[inputCols.IndexOf(HorizontalAxis)]);
                }

                newColTypes.AddRange(GetPlottedColumnIndexes(inputCols).Select(i => inputColTypes[i]));
            }

            return newColTypes;
        }

        /// <summary>The axis column, then the plotted columns (as <see cref="GetQuerySql"/> numbers them).</summary>
        internal override TieBreak GetTieBreak(int column)
        {
            var inputCols = InputDict[Inputs[0]].GetColumns();
            if (column == 0)
            {
                return GetInputTieBreak(0, inputCols.IndexOf(HorizontalAxis));
            }

            var plotted = GetPlottedColumnIndexes(inputCols);
            return column <= plotted.Count ? GetInputTieBreak(0, plotted[column - 1]) : TieBreak.None;
        }

        public override string GetQuerySql()
        {
            if (NodeType == LineChart || NodeType == AreaChart)
            {
                SortColumnIndexes = new List<int>() { GetColumns().IndexOf(HorizontalAxis) };
            }

            var input1 = InputDict[Inputs[0]];
            var inputCols = input1.GetColumns();

            var columns = new[] { inputCols.IndexOf(HorizontalAxis) }
                .Concat(GetPlottedColumnIndexes(inputCols))
                .Select((from, to) => string.Format("Column_{0:D} AS Column_{1:D}", from, to));

            return string.Format("SELECT {0} FROM {1}", string.Join(",", columns), input1.GetDependencySql());
        }

        public override bool IsConfigured()
        {
            var columns = GetColumns();
            return Inputs.Count == 1 && columns.Count > 0 && columns.Contains(HorizontalAxis);
        }
    }
}
