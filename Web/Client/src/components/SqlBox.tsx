// Dark, syntax-highlighted SQL panel (design: builder.html "Generated SQL").
import { useMemo } from 'react';
import { formatSql, tokenizeSql } from '../lib/sql';

export function SqlBox({ sql, comment }: { sql: string; comment?: string }) {
  const tokens = useMemo(() => tokenizeSql(formatSql(sql)), [sql]);
  return (
    <pre className="sql-box" aria-label="Generated SQL" tabIndex={0}>
      {comment && <span className="cmt">-- {comment}{'\n'}</span>}
      {tokens.map((t, i) => (t.kind === 'plain' ? t.text : <span key={i} className={t.kind}>{t.text}</span>))}
    </pre>
  );
}
