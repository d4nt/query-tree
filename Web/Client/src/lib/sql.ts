// Light-weight SQL pretty-printing + highlighting for the builder's "Generated SQL" box.
// The Engine emits one long line; this breaks it before major clauses and tags tokens
// so .sql-box can colour keywords and functions (as in the design mockup).

const CLAUSES = [
  'WITH', 'SELECT', 'FROM', 'WHERE', 'GROUP BY', 'ORDER BY', 'HAVING', 'UNION ALL', 'UNION',
  'INNER JOIN', 'LEFT OUTER JOIN', 'RIGHT OUTER JOIN', 'FULL OUTER JOIN', 'CROSS JOIN', 'LEFT JOIN', 'RIGHT JOIN', 'JOIN',
  'LIMIT', 'OFFSET', 'FETCH',
];

const KEYWORDS = new Set([
  'SELECT', 'FROM', 'WHERE', 'GROUP', 'BY', 'ORDER', 'HAVING', 'UNION', 'ALL', 'INNER', 'LEFT', 'RIGHT', 'FULL', 'OUTER',
  'CROSS', 'JOIN', 'ON', 'AS', 'AND', 'OR', 'NOT', 'IN', 'IS', 'NULL', 'LIKE', 'ILIKE', 'BETWEEN', 'ASC', 'DESC', 'LIMIT',
  'OFFSET', 'FETCH', 'NEXT', 'ROWS', 'ONLY', 'WITH', 'CASE', 'WHEN', 'THEN', 'ELSE', 'END', 'DISTINCT', 'TOP', 'OVER',
  'BINARY', 'TRUE', 'FALSE',
]);

export function formatSql(sql: string): string {
  let out = sql.replace(/\s+/g, ' ').trim();
  for (const clause of CLAUSES) {
    // Break before a clause whether it follows a space or an opening bracket.
    // (Template literal: "\\s" so the RegExp receives \s.)
    const re = new RegExp(`(\\s|\\()(${clause.replace(/ /g, '\\s+')})\\s`, 'gi');
    out = out.replace(re, (_m, before: string, kw: string) => `${before === '(' ? '(' : ''}\n${kw.toUpperCase()} `);
  }
  // Each CTE on its own line.
  out = out.replace(/\),\s*(\w+ AS \()/gi, '),\n$1');
  return out.replace(/^\n/, '');
}

export type SqlToken = { text: string; kind: 'kw' | 'fn' | 'str' | 'num' | 'plain' };

export function tokenizeSql(sql: string): SqlToken[] {
  const tokens: SqlToken[] = [];
  const re = /('(?:[^']|'')*')|(\b\d+(?:\.\d+)?\b)|([A-Za-z_][A-Za-z0-9_]*)(\s*\()?|(\s+|.)/g;
  let m: RegExpExecArray | null;
  while ((m = re.exec(sql))) {
    if (m[1]) tokens.push({ text: m[1], kind: 'str' });
    else if (m[2]) tokens.push({ text: m[2], kind: 'num' });
    else if (m[3]) {
      const upper = m[3].toUpperCase();
      if (KEYWORDS.has(upper)) tokens.push({ text: m[3], kind: 'kw' });
      else if (m[4]) tokens.push({ text: m[3], kind: 'fn' });
      else tokens.push({ text: m[3], kind: 'plain' });
      if (m[4]) tokens.push({ text: m[4], kind: 'plain' });
    } else tokens.push({ text: m[5] ?? '', kind: 'plain' });
  }
  return tokens;
}

/**
 * The engine compiles each node to a CTE named node_<id> ("-" → "_"). A node's own SQL
 * panel shows just that step; the full query is available from "Preview SQL".
 */
export function nodeStepSql(sql: string, nodeId: string): string {
  const alias = `node_${nodeId.replace(/-/g, '_')}`;
  const marker = `${alias} AS (`;
  const start = sql.indexOf(marker);
  if (start < 0) return sql;
  const bodyStart = start + marker.length;
  let depth = 1;
  let i = bodyStart;
  for (; i < sql.length && depth > 0; i++) {
    if (sql[i] === '(') depth++;
    else if (sql[i] === ')') depth--;
  }
  return sql.slice(bodyStart, i - 1).trim();
}
