using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace QueryTree.Engine
{
    public class SortNode : DataProcessorNode
    {
        private List<string> SortColumns;
        private List<bool> Directions = new List<bool>(); // true == ascending; a missing entry is descending

        public override void UpdateSettings(Dictionary<string, object> settings)
        {
            base.UpdateSettings(settings);

            if (settings.ContainsKey("SortColumns"))
            {
                SortColumns = EngineJson.Deserialize<List<string>>(settings["SortColumns"].ToString());
            }

            if (settings.ContainsKey("SortDirections"))
            {
                Directions = EngineJson.Deserialize<List<bool>>(settings["SortDirections"].ToString());
            }
        }

        public override string GetQuerySql()
        {
            var firstInput = InputDict[Inputs[0]];

            var sql = string.Format("SELECT * FROM {0}", firstInput.GetDependencySql());

            return sql;
        }

        /// <summary>
        /// The configured sort columns, skipping any that no longer exist upstream. With none
        /// left, the input's own order (if a Sort further up gave it one) still applies.
        /// </summary>
        internal override IList<SortKey> GetRowOrder()
        {
            var columns = GetColumns();
            var keys = (SortColumns ?? new List<string>())
                .Select((c, i) => new SortKey(columns.IndexOf(c), i < Directions.Count && Directions[i]))
                .Where(k => k.ColumnIndex >= 0)
                .ToList();

            return keys.Count > 0 ? keys : InputRowOrder();
        }

        public override bool IsConfigured()
        {
            return Inputs.Any() && GetColumns().Any();
        }
    }
}
