using System;
using System.Collections.Generic;
using System.Globalization;

namespace QueryTree.Engine
{
    public enum FilterOperator 
    {
        EqualTo,
        DoesNotEqual,
        GreaterThan,
        GreaterThanOrEqualTo,
        LessThan,
        LessThanOrEqualTo,
        StartsWith,
        EndsWith,
        Contains,
        DoesNotContain,
        IsEmpty,
        IsNotEmpty,
        Last24Hours,
        Next24Hours,
        Last7Days,
        Next7Days,
        ThisMonth,
        NextMonth,
        LastMonth,
        Last90Days,
        Next90Days,
        LastNDays,
        NextNDays
    }

    public class FilterNode : DataProcessorNode
    {
        public int? FilterColumnIndex { get; set; }
        public FilterOperator Operator { get; set; }
        public int? FilterCompareColumnIndex { get; set; }
        public string FilterValue1 { get; set; }
        public bool CaseSensitive { get; set; }

        public override void UpdateSettings(Dictionary<string, object> settings)
        {
            base.UpdateSettings(settings);

            if (settings.ContainsKey("FilterColumnIndex"))
                FilterColumnIndex = Convert.ToInt32(settings["FilterColumnIndex"]);

            if (settings.ContainsKey("Operator"))
                Operator = (FilterOperator)Enum.Parse(typeof(FilterOperator), (string)settings["Operator"]);

            if (settings.ContainsKey("FilterCompareColumnIndex") && settings["FilterCompareColumnIndex"] != null && !String.IsNullOrWhiteSpace(settings["FilterCompareColumnIndex"].ToString()))
                FilterCompareColumnIndex = Convert.ToInt32(settings["FilterCompareColumnIndex"]);

            if (settings.ContainsKey("FilterValue1") && settings["FilterValue1"] != null)
                FilterValue1 = Convert.ToString(settings["FilterValue1"], CultureInfo.InvariantCulture);
            else
                FilterValue1 = null;

            if (settings.ContainsKey("CaseSensitive"))
                CaseSensitive = (bool)settings["CaseSensitive"];
            else
                CaseSensitive = false;
        }

        /// <summary>Filtering keeps the rows' order and columns.</summary>
        internal override IList<SortKey> GetRowOrder()
        {
            return InputRowOrder();
        }

        public override bool IsConfigured()
        {
            var columns = GetColumns();
            return FilterColumnIndex.HasValue &&
               Inputs.Count > 0 &&
               (FilterCompareColumnIndex.HasValue ||
                FilterValue1 != null) &&
               (!IsNDaysOperator || TryGetDays(out _)) &&
               columns.Count > 0;
        }

        private bool IsNDaysOperator =>
            Operator == FilterOperator.LastNDays || Operator == FilterOperator.NextNDays;

        private bool TryGetDays(out int days) =>
            int.TryParse(FilterValue1, NumberStyles.Integer, CultureInfo.InvariantCulture, out days);

        /// <summary>
        /// The number of days for <see cref="FilterOperator.LastNDays"/> /
        /// <see cref="FilterOperator.NextNDays"/>. A value that isn't a whole number is refused
        /// (it used to leave the SQL as "WHERE " with nothing after it).
        /// </summary>
        private int Days()
        {
            if (!TryGetDays(out var days))
            {
                throw new QueryDefinitionException("The number of days in a \"last/next N days\" filter must be a whole number.");
            }
            return days;
        }

        /// <summary>
        /// PostgreSQL and Snowflake have no LIKE/ILIKE for numbers, dates, booleans, enums, XML
        /// or semi-structured values: the filter column is cast to text first. SQL Server and
        /// MySQL convert implicitly.
        /// </summary>
        private bool CastsToText(string columnType) =>
            (DatabaseType == DatabaseType.PostgreSQL || DatabaseType == DatabaseType.Snowflake) && IsLikeOperator
            && (!IsTextType(columnType) || IsCaseTyoStringType(columnType));

        /// <summary>
        /// PostgreSQL and Snowflake compare text case-sensitively (no case-insensitive default
        /// collation as on SQL Server / MySQL), so a case-insensitive filter needs ILIKE / LOWER.
        /// </summary>
        private bool HasCaseSensitiveText =>
            DatabaseType == DatabaseType.PostgreSQL || DatabaseType == DatabaseType.Snowflake;

        private bool UsesIlike => HasCaseSensitiveText && !CaseSensitive;

        private bool IsLikeOperator =>
            Operator == FilterOperator.StartsWith || Operator == FilterOperator.EndsWith ||
            Operator == FilterOperator.Contains || Operator == FilterOperator.DoesNotContain;

        private bool IsComparisonOperator =>
            Operator == FilterOperator.EqualTo || Operator == FilterOperator.DoesNotEqual ||
            Operator == FilterOperator.GreaterThan || Operator == FilterOperator.GreaterThanOrEqualTo ||
            Operator == FilterOperator.LessThan || Operator == FilterOperator.LessThanOrEqualTo;

        /// <summary>
        /// PostgreSQL and Snowflake text comparisons are case-sensitive, unlike SQL Server's CI collation:
        /// a case-insensitive =, &lt;&gt;, &gt;, &gt;=, &lt; or &lt;= lowers both sides (the
        /// filter column and the value or compare column). LIKE operators use ILIKE instead.
        /// </summary>
        private bool LowersBothSides(string columnType) =>
            HasCaseSensitiveText && IsTextType(columnType) && !CaseSensitive
            && IsComparisonOperator;

        private static readonly HashSet<string> TrueWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "1", "YES", "TRUE" };
        private static readonly HashSet<string> FalseWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "0", "NO", "FALSE" };

        /// <summary>
        /// The SQL for the user's filter value. The value itself never reaches the SQL text:
        /// it is a bind parameter (or an escaped literal in displayed SQL), except numbers and
        /// booleans, which are parsed and re-rendered so only digits/'.'/'-' or TRUE/FALSE/1/0
        /// are written.
        /// </summary>
        private string FilterValueSql(string columnType)
        {
            var value = FilterValue1 ?? "";

            if (IsLikeOperator)
            {
                switch (Operator)
                {
                    case FilterOperator.StartsWith:
                        value += "%";
                        break;
                    case FilterOperator.EndsWith:
                        value = "%" + value;
                        break;
                    default:
                        value = "%" + value + "%";
                        break;
                }
            }
            else if (IsBoolType(columnType))
            {
                if (DatabaseType == DatabaseType.PostgreSQL || DatabaseType == DatabaseType.Snowflake)
                {
                    return TrueWords.Contains(value.Trim()) ? "TRUE" : "FALSE";
                }
                if (TrueWords.Contains(value.Trim())) return "1";
                if (FalseWords.Contains(value.Trim())) return "0";
            }
            else if (IsNumberType(columnType) && SqlDialect.TryNumberLiteral(value, out var number))
            {
                return number;
            }

            var sql = ValueSql(value);

            // The column is lowered with it (see GetQuerySql): lowering only one side
            // ("Name > LOWER('M')") would compare mixed cases.
            if (LowersBothSides(columnType))
            {
                sql = "LOWER(" + sql + ")";
            }

            return sql;
        }

        public override string GetQuerySql()
        {
            if (Inputs.Count > 0)
            {
                var firstInput = InputDict[Inputs[0]];

                var columnTypes = GetColumnTypes();

                var sql = string.Format("SELECT * FROM {0} WHERE ", firstInput.GetDependencySql());

                if (DatabaseType == DatabaseType.MySQL)
                    if (CaseSensitive)
                        sql += "BINARY ";

                string compareValue;
                int days = 0;

                var filterColumnSpecifier = string.Format("{0}.Column_{1:D} ",
                                                          firstInput.GetNodeAlias(),
                                                          FilterColumnIndex);
                // Snowflake: whole days between today and the value's date, as SQL Server's
                // DATEDIFF(d, GETDATE(), x) counts them (day boundaries crossed).
                var snowflakeDays = string.Format("DATEDIFF(day, CURRENT_DATE(), CAST({0} AS DATE))", filterColumnSpecifier.TrimEnd());
                const string snowflakeMonthNow = "(MONTH(CURRENT_TIMESTAMP()) + 12 * YEAR(CURRENT_TIMESTAMP()))";
                switch (Operator)
                {
                    case FilterOperator.ThisMonth:
                        if (DatabaseType == DatabaseType.PostgreSQL)
                        {
                            sql += string.Format("(EXTRACT(MONTH FROM {0}) + 12 * EXTRACT(YEAR FROM {0})) - (EXTRACT(MONTH FROM NOW()) + 12 * EXTRACT(YEAR FROM NOW())) = 0", filterColumnSpecifier);
                        }
                        else if (DatabaseType == DatabaseType.MySQL)
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - (MONTH(NOW()) + 12 * YEAR(NOW())) = 0", filterColumnSpecifier);
                        }
                        else if (DatabaseType == DatabaseType.Snowflake)
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - {1} = 0", filterColumnSpecifier, snowflakeMonthNow);
                        }
                        else
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - (MONTH(GETDATE()) + 12 * YEAR(GETDATE())) = 0", filterColumnSpecifier);
                        }

                        break;
                    case FilterOperator.NextMonth:
                        if (DatabaseType == DatabaseType.PostgreSQL)
                        {
                            sql += string.Format("(EXTRACT(MONTH FROM {0}) + 12 * EXTRACT(YEAR FROM {0})) - (EXTRACT(MONTH FROM NOW()) + 12 * EXTRACT(YEAR FROM NOW())) = 1", filterColumnSpecifier);
                        }
                        else if (DatabaseType == DatabaseType.MySQL)
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - (MONTH(NOW()) + 12 * YEAR(NOW())) = 1", filterColumnSpecifier);
                        }
                        else if (DatabaseType == DatabaseType.Snowflake)
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - {1} = 1", filterColumnSpecifier, snowflakeMonthNow);
                        }
                        else
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - (MONTH(GETDATE()) + 12 * YEAR(GETDATE())) = 1", filterColumnSpecifier);
                        }

                        break;
                    case FilterOperator.LastMonth:
                        if (DatabaseType == DatabaseType.PostgreSQL)
                        {
                            sql += string.Format("(EXTRACT(MONTH FROM {0}) + 12 * EXTRACT(YEAR FROM {0})) - (EXTRACT(MONTH FROM NOW()) + 12 * EXTRACT(YEAR FROM NOW())) = -1", filterColumnSpecifier);
                        }
                        else if (DatabaseType == DatabaseType.MySQL)
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - (MONTH(NOW()) + 12 * YEAR(NOW())) = -1", filterColumnSpecifier);
                        }
                        else if (DatabaseType == DatabaseType.Snowflake)
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - {1} = -1", filterColumnSpecifier, snowflakeMonthNow);
                        }
                        else
                        {
                            sql += string.Format("(MONTH({0}) + 12 * YEAR({0})) - (MONTH(GETDATE()) + 12 * YEAR(GETDATE())) = -1", filterColumnSpecifier);
                        }

                        break;
                    case FilterOperator.Last24Hours:
                        switch (DatabaseType)
                        {
                            case DatabaseType.SQLServer:
                                sql += string.Format("{0} BETWEEN DATEADD(hour, -24, GETDATE()) AND GETDATE()", filterColumnSpecifier);
                                break;
                            case DatabaseType.PostgreSQL:
                                sql += string.Format("{0} BETWEEN NOW() - INTERVAL '24 hours' AND NOW()", filterColumnSpecifier);
                                break;
                            case DatabaseType.MySQL:
                                sql += string.Format("{0} BETWEEN NOW() - INTERVAL 24 HOUR AND NOW()", filterColumnSpecifier);
                                break;
                            case DatabaseType.Snowflake:
                                sql += string.Format("{0} BETWEEN DATEADD(hour, -24, CURRENT_TIMESTAMP()) AND CURRENT_TIMESTAMP()", filterColumnSpecifier);
                                break;
                        }
                        break;

                    case FilterOperator.Next24Hours:
                        switch (DatabaseType)
                        {
                            case DatabaseType.SQLServer:
                                sql += string.Format("{0} BETWEEN GETDATE() AND DATEADD(hour, 24, GETDATE())", filterColumnSpecifier);
                                break;
                            case DatabaseType.PostgreSQL:
                                sql += string.Format("{0} BETWEEN NOW() AND NOW() + INTERVAL '24 hours'", filterColumnSpecifier);
                                break;
                            case DatabaseType.MySQL:
                                sql += string.Format("{0} BETWEEN NOW() AND NOW() + INTERVAL 24 HOUR", filterColumnSpecifier);
                                break;
                            case DatabaseType.Snowflake:
                                sql += string.Format("{0} BETWEEN CURRENT_TIMESTAMP() AND DATEADD(hour, 24, CURRENT_TIMESTAMP())", filterColumnSpecifier);
                                break;
                        }
                        break;

                    case FilterOperator.Last7Days:
                        switch (DatabaseType)
                        {
                            case DatabaseType.SQLServer:
                                sql += string.Format("DATEDIFF(d, GETDATE(), {0}) BETWEEN -7 AND -1", filterColumnSpecifier);
                                break;
                            case DatabaseType.PostgreSQL:
                                sql += string.Format("{0}::date - NOW()::date BETWEEN -7 AND -1", filterColumnSpecifier);
                                break;
                            case DatabaseType.MySQL:
                                sql += string.Format("DATEDIFF({0}, NOW()) BETWEEN -7 AND -1", filterColumnSpecifier);
                                break;
                            case DatabaseType.Snowflake:
                                sql += snowflakeDays + " BETWEEN -7 AND -1";
                                break;
                        }
                        break;

                    case FilterOperator.Next7Days:
                        switch (DatabaseType)
                        {
                            case DatabaseType.SQLServer:
                                sql += string.Format("DATEDIFF(d, GETDATE(), {0}) BETWEEN 0 AND 6", filterColumnSpecifier);
                                break;
                            case DatabaseType.PostgreSQL:
                                sql += string.Format("{0}::date - NOW()::date BETWEEN 0 AND 6", filterColumnSpecifier);
                                break;
                            case DatabaseType.MySQL:
                                sql += string.Format("DATEDIFF({0}, NOW()) BETWEEN 0 AND 6", filterColumnSpecifier);
                                break;
                            case DatabaseType.Snowflake:
                                sql += snowflakeDays + " BETWEEN 0 AND 6";
                                break;
                        }
                        break;
                    case FilterOperator.Last90Days:
                        switch (DatabaseType)
                        {
                            case DatabaseType.SQLServer:
                                sql += string.Format("DATEDIFF(d, GETDATE(), {0}) BETWEEN -90 AND -1", filterColumnSpecifier);
                                break;
                            case DatabaseType.PostgreSQL:
                                sql += string.Format("{0}::date - NOW()::date BETWEEN -90 AND -1", filterColumnSpecifier);
                                break;
                            case DatabaseType.MySQL:
                                sql += string.Format("DATEDIFF({0}, NOW()) BETWEEN -90 AND -1", filterColumnSpecifier);
                                break;
                            case DatabaseType.Snowflake:
                                sql += snowflakeDays + " BETWEEN -90 AND -1";
                                break;
                        }

                        break;
                    case FilterOperator.Next90Days:
                        switch (DatabaseType)
                        {
                            case DatabaseType.SQLServer:
                                sql += string.Format("DATEDIFF(d, GETDATE(), {0}) BETWEEN 0 AND 89", filterColumnSpecifier);
                                break;
                            case DatabaseType.PostgreSQL:
                                sql += string.Format("{0}::date - NOW()::date BETWEEN 0 AND 89", filterColumnSpecifier);
                                break;
                            case DatabaseType.MySQL:
                                sql += string.Format("DATEDIFF({0}, NOW()) BETWEEN 0 AND 89", filterColumnSpecifier);
                                break;
                            case DatabaseType.Snowflake:
                                sql += snowflakeDays + " BETWEEN 0 AND 89";
                                break;
                        }

                        break;
                    case FilterOperator.LastNDays:
                        days = Days();
                        // Computed as a long and rendered invariantly: "-{days}" with a negative
                        // days would have produced "--5", which starts a SQL comment.
                        var from = SqlDialect.Integer(-(long)days);
                        switch (DatabaseType)
                        {
                            case DatabaseType.SQLServer:
                                sql += $"DATEDIFF(d, GETDATE(), {filterColumnSpecifier}) BETWEEN {from} AND -1";
                                break;
                            case DatabaseType.PostgreSQL:
                                sql += $"{filterColumnSpecifier}::date - NOW()::date BETWEEN {from} AND -1";
                                break;
                            case DatabaseType.MySQL:
                                sql += $"DATEDIFF({filterColumnSpecifier}, NOW()) BETWEEN {from} AND -1";
                                break;
                            case DatabaseType.Snowflake:
                                sql += $"{snowflakeDays} BETWEEN {from} AND -1";
                                break;
                        }
                        break;
                    case FilterOperator.NextNDays:
                        days = Days();
                        var to = SqlDialect.Integer((long)days - 1);
                        switch (DatabaseType)
                        {
                            case DatabaseType.SQLServer:
                                sql += $"DATEDIFF(d, GETDATE(), {filterColumnSpecifier}) BETWEEN 0 AND {to}";
                                break;
                            case DatabaseType.PostgreSQL:
                                sql += $"{filterColumnSpecifier}::date - NOW()::date BETWEEN 0 AND {to}";
                                break;
                            case DatabaseType.MySQL:
                                sql += $"DATEDIFF({filterColumnSpecifier}, NOW()) BETWEEN 0 AND {to}";
                                break;
                            case DatabaseType.Snowflake:
                                sql += $"{snowflakeDays} BETWEEN 0 AND {to}";
                                break;
                        }
                        break;
                    default:
                        if (LowersBothSides(columnTypes[FilterColumnIndex.Value]))
                        {
                            sql += string.Format("LOWER({0})", filterColumnSpecifier);
                        }
                        else if (CastsToText(columnTypes[FilterColumnIndex.Value]))
                        {
                            sql += string.Format(DatabaseType == DatabaseType.Snowflake ? "CAST({0} AS VARCHAR) " : "CAST({0} AS text) ", filterColumnSpecifier.TrimEnd());
                        }
                        else
                        {
                            sql += filterColumnSpecifier;
                        }

                        if (DatabaseType == DatabaseType.SQLServer
                                && IsQuotedType(columnTypes[FilterColumnIndex.Value])
                                && !IsDateType(columnTypes[FilterColumnIndex.Value]))
                        {
                            if (CaseSensitive)
                            {
                                sql += "COLLATE Latin1_General_CS_AS ";
                            }
                            else
                            {
                                sql += "COLLATE Latin1_General_CI_AS ";
                            }
                        }

                        if (Operator != FilterOperator.IsEmpty && Operator != FilterOperator.IsNotEmpty)
                        {
                            if (FilterCompareColumnIndex == null)
                            {
                                compareValue = FilterValueSql(columnTypes[FilterColumnIndex.Value]);
                            }
                            else
                            {
                                compareValue = string.Format("{0}.Column_{1:D}", firstInput.GetNodeAlias(), FilterCompareColumnIndex);
                                switch (Operator)
                                {
                                    case FilterOperator.StartsWith:
                                        compareValue = string.Format("CONCAT({0},'%')", compareValue);
                                        break;
                                    case FilterOperator.Contains:
                                    case FilterOperator.DoesNotContain:
                                        compareValue = string.Format("CONCAT('%',{0},'%')", compareValue);
                                        break;
                                    case FilterOperator.EndsWith:
                                        compareValue = string.Format("CONCAT('%',{0})", compareValue);
                                        break;
                                    default:
                                        // The filter column is lowered above: lower the other column too.
                                        if (LowersBothSides(columnTypes[FilterColumnIndex.Value]))
                                        {
                                            compareValue = string.Format("LOWER({0})", compareValue);
                                        }
                                        break;
                                }
                            }

                            switch (Operator)
                            {
                                case FilterOperator.EqualTo:
                                    sql += string.Format("= {0}", compareValue);
                                    break;
                                case FilterOperator.DoesNotEqual:
                                    sql += string.Format("<> {0}", compareValue);
                                    break;
                                case FilterOperator.GreaterThanOrEqualTo:
                                    sql += string.Format(">= {0}", compareValue);
                                    break;
                                case FilterOperator.GreaterThan:
                                    sql += string.Format("> {0}", compareValue);
                                    break;
                                case FilterOperator.LessThanOrEqualTo:
                                    sql += string.Format("<= {0}", compareValue);
                                    break;
                                case FilterOperator.LessThan:
                                    sql += string.Format("< {0}", compareValue);
                                    break;
                                case FilterOperator.StartsWith:
                                    if (UsesIlike)
                                    {
                                        sql += string.Format("ILIKE {0}", compareValue);
                                    }
                                    else
                                    {
                                        sql += string.Format("LIKE {0}", compareValue);
                                    }

                                    break;
                                case FilterOperator.Contains:
                                    if (UsesIlike)
                                    {
                                        sql += string.Format("ILIKE {0}", compareValue);
                                    }
                                    else
                                    {
                                        sql += string.Format("LIKE {0}", compareValue);
                                    }

                                    break;
                                case FilterOperator.DoesNotContain:
                                    if (UsesIlike)
                                    {
                                        sql += string.Format("NOT ILIKE {0}", compareValue);
                                    }
                                    else
                                    {
                                        sql += string.Format("NOT LIKE {0}", compareValue);
                                    }

                                    break;
                                case FilterOperator.EndsWith:
                                    if (UsesIlike)
                                    {
                                        sql += string.Format("ILIKE {0}", compareValue);
                                    }
                                    else
                                    {
                                        sql += string.Format("LIKE {0}", compareValue);
                                    }

                                    break;
                            }
                        }
                        else if (Operator == FilterOperator.IsEmpty)
                        {
                            sql += "IS NULL";
                        }
                        else if (Operator == FilterOperator.IsNotEmpty)
                        {
                            sql += "IS NOT NULL";
                        }

                        break;
                }

                return sql;
            }
            else
                return "SELECT NULL";
        }
	}
}
