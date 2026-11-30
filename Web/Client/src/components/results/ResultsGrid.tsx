// Results table with search, column sorting and pagination (design: report.html).
//
// Two modes, chosen by the caller:
//  - "client": all rows are loaded; search, sort and paging work over the full result.
//  - "server": only the current page is loaded; paging asks the caller for other pages,
//    and search/sort apply to the visible page (the UI says so).
import { useEffect, useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import type { CellValue } from '../../lib/types';
import { compareCells, formatCell, formatNumber, isNumericType } from '../../lib/util';
import { IconChevronLeft, IconChevronRight, IconChevronsLeft, IconChevronsRight, IconSearch } from '../icons';

export interface GridData {
  columns: string[];
  columnTypes: string[];
  rows: CellValue[][];
  rowCount: number;
}

type Sort = { col: number; dir: 'asc' | 'desc' } | null;

export function ResultsGrid({
  data,
  mode,
  page,
  pageSize,
  onPage,
  onPageSize,
  loading,
  toolbarExtra,
  pageSizes = [25, 50, 100, 250],
  compact,
}: {
  data: GridData;
  mode: 'client' | 'server';
  /** 0-based page index. */
  page: number;
  pageSize: number;
  onPage: (page: number) => void;
  onPageSize: (size: number) => void;
  loading?: boolean;
  toolbarExtra?: ReactNode;
  pageSizes?: number[];
  compact?: boolean;
}) {
  const [search, setSearch] = useState('');
  const [sort, setSort] = useState<Sort>(null);

  // A different result set invalidates the sort.
  useEffect(() => setSort(null), [data.columns.join('\u0001')]);

  const filtered = useMemo(() => {
    const term = search.trim().toLowerCase();
    let rows = data.rows;
    if (term) rows = rows.filter((r) => r.some((v, i) => formatCell(v, data.columnTypes[i]).toLowerCase().includes(term)));
    if (sort) {
      const { col, dir } = sort;
      rows = [...rows].sort((a, b) => (dir === 'asc' ? 1 : -1) * compareCells(a[col], b[col]));
    }
    return rows;
  }, [data.rows, data.columnTypes, search, sort]);

  const total = mode === 'client' ? filtered.length : data.rowCount;
  const pageCount = Math.max(1, Math.ceil(total / pageSize));
  const safePage = Math.min(page, pageCount - 1);
  const visible = mode === 'client' ? filtered.slice(safePage * pageSize, safePage * pageSize + pageSize) : filtered;
  const first = total === 0 ? 0 : safePage * pageSize + 1;
  const last = mode === 'client' ? Math.min(total, (safePage + 1) * pageSize) : Math.min(total, safePage * pageSize + data.rows.length);

  useEffect(() => {
    if (page !== safePage) onPage(safePage);
  }, [page, safePage, onPage]);

  function toggleSort(col: number) {
    setSort((s) => (s?.col !== col ? { col, dir: 'asc' } : s.dir === 'asc' ? { col, dir: 'desc' } : null));
  }

  const numeric = data.columnTypes.map((t) => isNumericType(t));

  return (
    <>
      <div className="results-toolbar">
        <label className="search">
          <IconSearch />
          <input
            placeholder={mode === 'server' ? 'Search this page…' : 'Search in results…'}
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              if (mode === 'client') onPage(0);
            }}
            aria-label="Search in results"
          />
        </label>
        <span className="badge">
          {formatNumber(data.rowCount)} {data.rowCount === 1 ? 'row' : 'rows'} · {data.columns.length}{' '}
          {data.columns.length === 1 ? 'column' : 'columns'}
        </span>
        {search && mode === 'client' && <span className="faint" style={{ fontSize: 12 }}>{formatNumber(filtered.length)} match</span>}
        {mode === 'server' && (sort || search) && <span className="faint" style={{ fontSize: 12 }}>Sorting and search apply to this page.</span>}
        <span className="spacer" />
        {loading && <span className="spinner spinner-sm" aria-label="Loading" />}
        {toolbarExtra}
      </div>

      <div className="table-wrap results-grid" style={compact ? { maxHeight: 'none' } : undefined}>
        <table className="tbl">
          <thead>
            <tr>
              {data.columns.map((c, i) => {
                const state = sort?.col === i ? (sort.dir === 'asc' ? 'sorted-asc' : 'sorted-desc') : '';
                return (
                  <th
                    key={i}
                    className={`sortable ${state} ${numeric[i] ? 'num' : ''}`}
                    aria-sort={sort?.col === i ? (sort.dir === 'asc' ? 'ascending' : 'descending') : 'none'}
                  >
                    <button type="button" className="th-sort" onClick={() => toggleSort(i)} title={data.columnTypes[i]}>
                      {c}
                    </button>
                  </th>
                );
              })}
            </tr>
          </thead>
          <tbody>
            {visible.map((r, ri) => (
              <tr key={ri}>
                {r.map((v, ci) =>
                  v === null ? (
                    <td key={ci} className="null-cell">
                      null
                    </td>
                  ) : (
                    <td key={ci} className={numeric[ci] ? 'num' : ''} title={String(v)}>
                      {formatCell(v, data.columnTypes[ci])}
                    </td>
                  )
                )}
              </tr>
            ))}
            {visible.length === 0 && (
              <tr>
                <td colSpan={Math.max(1, data.columns.length)} className="faint" style={{ textAlign: 'center', padding: 28 }}>
                  {search ? 'No rows match your search.' : 'This report returned no rows.'}
                </td>
              </tr>
            )}
          </tbody>
        </table>
      </div>

      <Pagination
        page={safePage}
        pageCount={pageCount}
        label={total === 0 ? 'No rows' : `Rows ${formatNumber(first)}–${formatNumber(last)} of ${formatNumber(total)}`}
        onPage={onPage}
        pageSize={pageSize}
        pageSizes={pageSizes}
        onPageSize={onPageSize}
      />
    </>
  );
}

export function Pagination({
  page,
  pageCount,
  label,
  onPage,
  pageSize,
  pageSizes,
  onPageSize,
}: {
  page: number;
  pageCount: number;
  label: string;
  onPage: (p: number) => void;
  pageSize: number;
  pageSizes: number[];
  onPageSize: (n: number) => void;
}) {
  // 1 … p-1 p p+1 … N
  const pages: (number | 'gap')[] = [];
  const add = (p: number) => {
    if (p >= 0 && p < pageCount && !pages.includes(p)) pages.push(p);
  };
  add(0);
  if (page - 1 > 1) pages.push('gap');
  add(page - 1);
  add(page);
  add(page + 1);
  if (page + 1 < pageCount - 2) pages.push('gap');
  add(pageCount - 1);

  return (
    <nav className="pagination" aria-label="Results pages">
      <span className="lbl" aria-live="polite">
        {label}
      </span>
      <button type="button" className="page-num" disabled={page === 0} onClick={() => onPage(0)} aria-label="First page">
        <IconChevronsLeft />
      </button>
      <button type="button" className="page-num" disabled={page === 0} onClick={() => onPage(page - 1)} aria-label="Previous page">
        <IconChevronLeft />
      </button>
      {pages.map((p, i) =>
        p === 'gap' ? (
          <span key={`g${i}`} className="faint" style={{ padding: '0 4px' }}>
            …
          </span>
        ) : (
          <button
            key={p}
            type="button"
            className={`page-num ${p === page ? 'active' : ''}`}
            aria-current={p === page ? 'page' : undefined}
            onClick={() => onPage(p)}
          >
            {p + 1}
          </button>
        )
      )}
      <button type="button" className="page-num" disabled={page >= pageCount - 1} onClick={() => onPage(page + 1)} aria-label="Next page">
        <IconChevronRight />
      </button>
      <button type="button" className="page-num" disabled={page >= pageCount - 1} onClick={() => onPage(pageCount - 1)} aria-label="Last page">
        <IconChevronsRight />
      </button>
      <span className="spacer" />
      <select className="input page-size" value={pageSize} onChange={(e) => onPageSize(Number(e.target.value))} aria-label="Rows per page">
        {pageSizes.map((n) => (
          <option key={n} value={n}>
            {n} rows / page
          </option>
        ))}
      </select>
    </nav>
  );
}
