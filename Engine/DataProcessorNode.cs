using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace QueryTree.Engine
{
    public abstract class DataProcessorNode : NodeBase
    {
        public IList<string> Inputs { get; set; }

        public IDictionary<string, NodeBase> InputDict { get; set; } // TODO: The engine must pass the nodes a map of their inputs before asking for a query from them

        public override void UpdateSettings(Dictionary<string, object> settings)
        {
            base.UpdateSettings(settings);

            if (settings.ContainsKey("Inputs"))
            {
                Inputs = EngineJson.Deserialize<List<string>>(settings["Inputs"].ToString());
            }
        }

        internal override void FetchOrderedDependencies(IList<NodeBase> dependencies)
        {
            base.FetchOrderedDependencies(dependencies);

            foreach (var inputId in Inputs)
            {
                InputDict[inputId].FetchOrderedDependencies(dependencies);
            }
        }

        /// <summary>The row order carried by input <paramref name="input"/> (see <see cref="NodeBase.GetRowOrder"/>).</summary>
        private protected IList<SortKey> InputRowOrder(int input = 0)
        {
            return Inputs != null && InputDict != null && Inputs.Count > input && InputDict.TryGetValue(Inputs[input], out var node)
                ? node.GetRowOrder()
                : null;
        }

        /// <summary>By default the columns are the first input's.</summary>
        internal override TieBreak GetTieBreak(int column)
        {
            return GetInputTieBreak(0, column);
        }

        private protected TieBreak GetInputTieBreak(int input, int column)
        {
            return Inputs != null && InputDict != null && Inputs.Count > input
                && InputDict.TryGetValue(Inputs[input], out var node)
                ? node.GetTieBreak(column)
                : TieBreak.None;
        }

        /// <summary>
        /// Medians and quartiles are calculated over numbers only. A column whose type is known not to hold them
        /// (text, dates, booleans) is refused with a clear message instead of a database error
        /// (PostgreSQL has no percentile_cont over text; MySQL would silently average converted
        /// strings). Unknown types are left to the database.
        /// </summary>
        /// <param name="calculation">What needs the numbers, to start the message with.</param>
        /// <param name="alternative">What else the message suggests, after "Choose a number column".</param>
        private protected void EnsureColumnIsNumeric(string calculation, string columnName, string columnType, string alternative = "")
        {
            if (columnType == null || IsNumberType(columnType)) return;

            if (IsTextType(columnType) || IsDateType(columnType) || IsBoolType(columnType))
            {
                throw new QueryDefinitionException(string.Format(
                    "{0} needs a column of numbers, but '{1}' is {2}. Choose a number column{3}.",
                    calculation, columnName, columnType, alternative));
            }
        }

        /// <summary>
        /// The value a median or quartile is taken over, as a floating-point number so that a value between
        /// two others has no integer truncation or overflow (PostgreSQL's
        /// percentile_cont works in double precision; the other dialects match it).
        /// </summary>
        private protected string GetNumberValueSql(int columnIndex, string columnType)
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
                    // MySQL's own arithmetic on integers and decimals is exact (AVG, and a value times a
                    // DECIMAL weight), on floats DOUBLE, and CAST(... AS DOUBLE) needs 8.0.17.
                    return column;
            }
        }

		/// <summary>
		/// Based on this node's inputs and settings, what columns will it 
        /// return, default implementation returns all the columns from its 
        /// first input
        /// </summary>
        /// <returns>The columns.</returns>
	    public override IList<string> GetColumns()
        {
            if (InputDict.Count > 0)
                return InputDict[Inputs[0]].GetColumns();
            else
                return new List<string>();
        }

		/// <summary>
		/// Based on this node's inputs and settings, what will the types of 
        /// its columns be
		/// </summary>
		/// <returns>The column types.</returns>
		public override IList<string> GetColumnTypes()
        {
            if (InputDict.Count > 0)
                return InputDict[Inputs[0]].GetColumnTypes();
            else
                return new List<string>();
        }
	}
}
