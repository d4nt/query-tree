using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace QueryTree.Engine
{
    /// <summary>
    /// Per-dialect quoting for the text the Engine writes into SQL. Every piece of
    /// user- or schema-controlled text that reaches generated SQL goes through one of:
    /// <list type="bullet">
    /// <item><see cref="QuoteIdentifier"/> / <see cref="QuoteTableName"/> for names (tables,
    /// columns, output aliases), which escape the dialect's closing quote character;</item>
    /// <item>a bind parameter (<see cref="SqlValues"/>) for values typed by users;</item>
    /// <item><see cref="StringLiteral"/> only when SQL is rendered for display (never run).</item>
    /// </list>
    /// Node ids are the one exception: they are written unquoted into aliases, so they are
    /// validated instead (<see cref="QueryDefinitionValidator"/>).
    /// </summary>
    public static class SqlDialect
    {
        /// <summary>
        /// Quotes one identifier: <c>[x]</c> (SQL Server), <c>"x"</c> (PostgreSQL) or
        /// <c>`x`</c> (MySQL), doubling the closing quote character inside the name so the
        /// name can't end the identifier early.
        /// </summary>
        public static string QuoteIdentifier(DatabaseType type, string name)
        {
            name = name ?? "";
            switch (type)
            {
                case DatabaseType.SQLServer:
                    return "[" + name.Replace("]", "]]") + "]";
                case DatabaseType.PostgreSQL:
                    return "\"" + name.Replace("\"", "\"\"") + "\"";
                default:
                    return "`" + name.Replace("`", "``") + "`";
            }
        }

        /// <summary>
        /// Quotes a table name as the schema introspection displays it. SQL Server and
        /// PostgreSQL names may be <c>schema.table</c> (each part quoted); MySQL names are
        /// a single identifier.
        /// </summary>
        public static string QuoteTableName(DatabaseType type, string table)
        {
            table = table ?? "";
            switch (type)
            {
                case DatabaseType.SQLServer:
                case DatabaseType.PostgreSQL:
                    return string.Join(".", table.Split('.').Select(part => QuoteIdentifier(type, part)));
                default:
                    return QuoteIdentifier(type, table);
            }
        }

        /// <summary>
        /// A string literal for <b>displayed</b> SQL (the builder's "SQL" view). Executed SQL
        /// binds values as parameters instead. SQL Server: <c>N'...'</c> with <c>''</c>;
        /// PostgreSQL: <c>'...'</c>, or <c>E'...'</c> with backslashes doubled when the value has
        /// any (correct whatever <c>standard_conforming_strings</c> is); MySQL: <c>'...'</c>
        /// with <c>''</c> and backslashes doubled (MySQL treats <c>\</c> as an escape by default).
        /// </summary>
        public static string StringLiteral(DatabaseType type, string value)
        {
            if (value == null) return "NULL";

            switch (type)
            {
                case DatabaseType.SQLServer:
                    return "N'" + value.Replace("'", "''") + "'";
                case DatabaseType.PostgreSQL:
                    if (value.Contains('\\'))
                    {
                        return "E'" + value.Replace("\\", "\\\\").Replace("'", "''") + "'";
                    }
                    return "'" + value.Replace("'", "''") + "'";
                default:
                    return "'" + value.Replace("\\", "\\\\").Replace("'", "''").Replace("\0", "\\0") + "'";
            }
        }

        /// <summary>
        /// Parses a user-typed number (invariant culture, optional sign/decimal point/exponent)
        /// and re-renders it, so only digits, '.', and a leading '-' can reach the SQL.
        /// </summary>
        public static bool TryNumberLiteral(string value, out string literal)
        {
            literal = null;
            if (string.IsNullOrWhiteSpace(value)) return false;

            if (decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                literal = number.ToString(CultureInfo.InvariantCulture);
                return true;
            }

            return false;
        }

        /// <summary>An integer rendered for SQL (invariant culture: '-' never becomes U+2212).</summary>
        public static string Integer(long value) => value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Collects the user-typed values one SQL text needs. In parameter mode each distinct
    /// value becomes a named bind parameter (<c>@qtp0</c>, <c>@qtp1</c>, …); in display
    /// mode the value is written as a dialect string literal instead.
    /// </summary>
    public sealed class SqlValues
    {
        public const string ParameterPrefix = "@qtp";

        private readonly DatabaseType _type;
        private readonly bool _inline;
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<KeyValuePair<string, string>> _parameters = new List<KeyValuePair<string, string>>();

        public SqlValues(DatabaseType type, bool inline)
        {
            _type = type;
            _inline = inline;
        }

        /// <summary>Parameters in the order they were added: (name including '@', value).</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Parameters => _parameters;

        /// <summary>The SQL text standing for <paramref name="value"/>: a placeholder, or a literal when displaying.</summary>
        public string Text(string value)
        {
            if (_inline) return SqlDialect.StringLiteral(_type, value);

            value = value ?? "";
            if (!_names.TryGetValue(value, out var name))
            {
                name = ParameterPrefix + _parameters.Count.ToString(CultureInfo.InvariantCulture);
                _names[value] = name;
                _parameters.Add(new KeyValuePair<string, string>(name, value));
            }
            return name;
        }
    }

    /// <summary>SQL ready to run plus its bind parameters (all strings).</summary>
    public sealed class EngineCommand
    {
        public EngineCommand(string sql, IReadOnlyList<KeyValuePair<string, string>> parameters)
        {
            Sql = sql;
            Parameters = parameters;
        }

        public string Sql { get; }

        /// <summary>(name including '@', value) pairs referenced by <see cref="Sql"/>.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Parameters { get; }
    }
}
