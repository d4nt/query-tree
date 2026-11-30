// QueryTree design-system components (classes from styles/base.css + app.css).
import { createContext, useCallback, useContext, useEffect, useId, useRef, useState } from 'react';
import type { ButtonHTMLAttributes, CSSProperties, ReactNode } from 'react';
import { Link } from 'react-router-dom';
import type { LinkProps } from 'react-router-dom';
import { ApiError, errorMessage } from '../lib/api';
import { roleMeta } from '../lib/util';
import type { RoleKey } from '../lib/util';
import { avatarClass, initials } from '../lib/util';
import { IconAlert, IconCheck, IconCheckCircle, IconInfo, IconMore, IconWarning, IconX } from './icons';

// ------------------------------------------------------------------ Buttons

type ButtonVariant = 'primary' | 'secondary' | 'ghost' | 'danger' | 'danger-soft';

function btnClass(variant: ButtonVariant, size?: 'sm' | 'lg', extra = '') {
  return ['btn', `btn-${variant}`, size ? `btn-${size}` : '', extra].filter(Boolean).join(' ');
}

export function Button({
  variant = 'secondary',
  size,
  loading,
  icon,
  children,
  className = '',
  type = 'button',
  disabled,
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & {
  variant?: ButtonVariant;
  size?: 'sm' | 'lg';
  loading?: boolean;
  icon?: ReactNode;
}) {
  return (
    <button
      type={type}
      className={btnClass(variant, size, className)}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      {...rest}
    >
      {loading ? <span className="spinner spinner-sm" aria-hidden="true" /> : icon}
      {children}
    </button>
  );
}

/** A router link styled as a button. */
export function ButtonLink({
  variant = 'secondary',
  size,
  icon,
  children,
  className = '',
  ...rest
}: LinkProps & { variant?: ButtonVariant; size?: 'sm' | 'lg'; icon?: ReactNode }) {
  return (
    <Link className={btnClass(variant, size, className)} {...rest}>
      {icon}
      {children}
    </Link>
  );
}

export function IconBtn({
  label,
  children,
  className = '',
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { label: string }) {
  return (
    <button type="button" className={`icon-btn ${className}`} title={label} aria-label={label} {...rest}>
      {children}
    </button>
  );
}

// ------------------------------------------------------------------ Badges

export type Tone = 'default' | 'success' | 'warning' | 'danger' | 'info' | 'primary';

/** A role shown as a coloured tag (Admin / Builder / Viewer / Org admin / no access). */
export function RoleTag({ role, title, style, children }: { role: RoleKey; title?: string; style?: CSSProperties; children?: ReactNode }) {
  const meta = roleMeta(role);
  return (
    <span className={`perm ${meta.className}`} title={title} style={style}>
      {children ?? meta.label}
    </span>
  );
}

export function Badge({
  tone = 'default',
  dot,
  children,
  title,
}: {
  tone?: Tone;
  dot?: boolean;
  children: ReactNode;
  title?: string;
}) {
  return (
    <span className={`badge ${tone !== 'default' ? `badge-${tone}` : ''}`} title={title}>
      {dot && <span className="dot" />}
      {children}
    </span>
  );
}

// ------------------------------------------------------------------ Alerts & errors

export function Alert({
  tone,
  title,
  children,
  action,
  className = '',
}: {
  tone: 'success' | 'danger' | 'warning' | 'info';
  title?: ReactNode;
  children?: ReactNode;
  action?: ReactNode;
  className?: string;
}) {
  const Icon = tone === 'success' ? IconCheckCircle : tone === 'info' ? IconInfo : tone === 'warning' ? IconWarning : IconAlert;
  return (
    <div className={`alert alert-${tone} ${className}`} role={tone === 'danger' ? 'alert' : 'status'}>
      <Icon />
      <div className="grow">
        {title && <div className="alert-title">{title}</div>}
        {children != null && <div className="alert-body">{children}</div>}
      </div>
      {action}
    </div>
  );
}

/**
 * The single error language from the design: validation problems, "not found / no
 * access" and generic failures render as an alert; database (upstream) failures get
 * their own explanatory panel via <UpstreamError>.
 */
export function ErrorAlert({ error, title }: { error: unknown; title?: string }) {
  if (error instanceof ApiError && error.code === 'upstream_error') {
    return <UpstreamError message={error.message} />;
  }
  const message =
    error instanceof ApiError && error.code === 'not_found' ? "This item doesn't exist or you don't have access to it." : errorMessage(error);
  return (
    <Alert tone="danger" title={title ?? (error instanceof ApiError && error.code === 'validation' ? 'Please check the details' : 'Something went wrong')}>
      {message}
    </Alert>
  );
}

export function UpstreamError({ message, actions }: { message: string; actions?: ReactNode }) {
  return (
    <div className="card upstream-error" role="alert">
      <div className="card-body upstream-error-body">
        <div className="empty-icon danger-icon">
          <IconAlert />
        </div>
        <div className="grow">
          <h3>Query failed on the database</h3>
          <p className="muted">
            The report could not be run because the target database rejected the query
            {message && (
              <>
                {' '}(<span className="mono">{message}</span>)
              </>
            )}
            . This is an <strong>upstream error</strong> — the connection details may be fine, but the database
            state changed (for example a table was renamed or dropped) or it is unreachable. Your report definition is
            unchanged.
          </p>
          {actions && <div className="row" style={{ gap: 8 }}>{actions}</div>}
        </div>
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ Card / Tabs

export function Tabs<T extends string>({
  tabs,
  active,
  onChange,
  pill,
  label,
}: {
  tabs: { id: T; label: ReactNode; hidden?: boolean }[];
  active: T;
  onChange: (id: T) => void;
  pill?: boolean;
  label?: string;
}) {
  return (
    <div className={pill ? 'pill-tabs' : 'tabs'} role="tablist" aria-label={label}>
      {tabs
        .filter((t) => !t.hidden)
        .map((t) => (
          <button
            key={t.id}
            type="button"
            role="tab"
            aria-selected={active === t.id}
            className={`tab ${active === t.id ? 'active' : ''}`}
            onClick={() => onChange(t.id)}
          >
            {t.label}
          </button>
        ))}
    </div>
  );
}

// ------------------------------------------------------------------ Forms

/** Label + control + hint/error. Children receive the generated id via render prop or `id`. */
export function Field({
  label,
  hint,
  error,
  children,
  required,
  className = '',
  style,
}: {
  label: ReactNode;
  hint?: ReactNode;
  error?: string;
  children: ReactNode | ((id: string) => ReactNode);
  required?: boolean;
  className?: string;
  style?: React.CSSProperties;
}) {
  const id = useId();
  return (
    <div className={`field ${className}`} style={style}>
      <label htmlFor={id}>
        {label}
        {required && <span className="req" aria-hidden="true"> *</span>}
      </label>
      {typeof children === 'function' ? children(id) : children}
      {hint && !error && <span className="hint">{hint}</span>}
      {error && (
        <span className="error" role="alert">
          {error}
        </span>
      )}
    </div>
  );
}

export function Input({ invalid, className = '', ...rest }: React.ComponentProps<'input'> & { invalid?: boolean }) {
  return <input className={`input ${invalid ? 'invalid' : ''} ${className}`} aria-invalid={invalid || undefined} {...rest} />;
}

export function Select({
  children,
  invalid,
  className = '',
  ...rest
}: React.SelectHTMLAttributes<HTMLSelectElement> & { invalid?: boolean }) {
  return (
    <select className={`input ${invalid ? 'invalid' : ''} ${className}`} aria-invalid={invalid || undefined} {...rest}>
      {children}
    </select>
  );
}

export function Textarea({
  invalid,
  className = '',
  ...rest
}: React.TextareaHTMLAttributes<HTMLTextAreaElement> & { invalid?: boolean }) {
  return <textarea className={`input ${invalid ? 'invalid' : ''} ${className}`} aria-invalid={invalid || undefined} {...rest} />;
}

export function Toggle({
  checked,
  onChange,
  label,
  id,
}: {
  checked: boolean;
  onChange: (v: boolean) => void;
  label: string;
  id?: string;
}) {
  return (
    <button
      id={id}
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      className={`toggle ${checked ? 'on' : ''}`}
      onClick={() => onChange(!checked)}
    />
  );
}

export function Segmented<T extends string>({
  options,
  value,
  onChange,
  label,
  size,
}: {
  options: { value: T; label: ReactNode; disabled?: boolean }[];
  value: T;
  onChange: (v: T) => void;
  label: string;
  size?: 'sm';
}) {
  return (
    <div className={`segmented ${size === 'sm' ? 'segmented-sm' : ''}`} role="radiogroup" aria-label={label}>
      {options.map((o) => (
        <button
          key={o.value}
          type="button"
          role="radio"
          aria-checked={value === o.value}
          disabled={o.disabled}
          className={value === o.value ? 'active' : ''}
          onClick={() => onChange(o.value)}
        >
          {o.label}
        </button>
      ))}
    </div>
  );
}

// ------------------------------------------------------------------ Empty / Loading

export function EmptyState({
  icon,
  title,
  children,
  action,
}: {
  icon: ReactNode;
  title: string;
  children?: ReactNode;
  action?: ReactNode;
}) {
  return (
    <div className="empty">
      <div className="empty-icon">{icon}</div>
      <h3>{title}</h3>
      {children && <p>{children}</p>}
      {action && <div className="row" style={{ justifyContent: 'center', flexWrap: 'wrap' }}>{action}</div>}
    </div>
  );
}

export function Loading({ label = 'Loading…', inline }: { label?: string; inline?: boolean }) {
  return (
    <div className={`row ${inline ? '' : 'loading-block'}`} role="status" aria-live="polite">
      <span className="spinner" aria-hidden="true" />
      <span className="muted">{label}</span>
    </div>
  );
}

export function Skeleton({ width = '100%', height = 14 }: { width?: number | string; height?: number }) {
  return <span className="skeleton" style={{ display: 'block', width, height }} aria-hidden="true" />;
}

// ------------------------------------------------------------------ Modal

export function Modal({
  title,
  subtitle,
  icon,
  onClose,
  children,
  footer,
  width,
}: {
  title: string;
  subtitle?: ReactNode;
  icon?: ReactNode;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  width?: number;
}) {
  const dialogRef = useRef<HTMLDivElement>(null);
  const titleId = useId();

  useEffect(() => {
    const previouslyFocused = document.activeElement as HTMLElement | null;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
      if (e.key === 'Tab' && dialogRef.current) {
        // Keep focus inside the dialog.
        const focusables = dialogRef.current.querySelectorAll<HTMLElement>(
          'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'
        );
        if (focusables.length === 0) return;
        const first = focusables[0];
        const last = focusables[focusables.length - 1];
        if (e.shiftKey && document.activeElement === first) {
          e.preventDefault();
          last.focus();
        } else if (!e.shiftKey && document.activeElement === last) {
          e.preventDefault();
          first.focus();
        }
      }
    };
    window.addEventListener('keydown', onKey);
    // Focus the first form control, else the dialog itself.
    const firstInput = dialogRef.current?.querySelector<HTMLElement>('.modal-body input, .modal-body select, .modal-body textarea, .modal-body button');
    (firstInput ?? dialogRef.current)?.focus();
    return () => {
      window.removeEventListener('keydown', onKey);
      previouslyFocused?.focus?.();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  return (
    <div className="modal-backdrop" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div
        className="modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        ref={dialogRef}
        tabIndex={-1}
        style={width ? { width } : undefined}
      >
        <div className="modal-head">
          {icon && <span className="modal-icon">{icon}</span>}
          <div className="grow">
            <h3 id={titleId}>{title}</h3>
            {subtitle && <p className="faint" style={{ fontSize: 12 }}>{subtitle}</p>}
          </div>
          <IconBtn label="Close" onClick={onClose}>
            <IconX />
          </IconBtn>
        </div>
        <div className="modal-body">{children}</div>
        {footer && <div className="modal-foot">{footer}</div>}
      </div>
    </div>
  );
}

export function ConfirmDialog({
  title,
  message,
  confirmLabel = 'Delete',
  danger = true,
  loading,
  error,
  onConfirm,
  onClose,
}: {
  title: string;
  message: ReactNode;
  confirmLabel?: string;
  danger?: boolean;
  loading?: boolean;
  error?: unknown;
  onConfirm: () => void;
  onClose: () => void;
}) {
  return (
    <Modal
      title={title}
      icon={danger ? <span className="danger-icon-sm"><IconWarning /></span> : undefined}
      onClose={onClose}
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button variant={danger ? 'danger' : 'primary'} loading={loading} onClick={onConfirm}>
            {confirmLabel}
          </Button>
        </>
      }
    >
      <div className="muted" style={{ fontSize: 13.5 }}>{message}</div>
      {error != null && (
        <div style={{ marginTop: 12 }}>
          <ErrorAlert error={error} />
        </div>
      )}
    </Modal>
  );
}

// ------------------------------------------------------------------ Dropdown menu

export function Menu({
  label = 'More actions',
  items,
}: {
  label?: string;
  items: ({ label: string; onSelect: () => void; danger?: boolean; hidden?: boolean } | false | null | undefined)[];
}) {
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  const visible = items.filter((i): i is { label: string; onSelect: () => void; danger?: boolean } => !!i && !i.hidden);

  useEffect(() => {
    if (!open) return;
    const onDoc = (e: MouseEvent) => ref.current && !ref.current.contains(e.target as Node) && setOpen(false);
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && setOpen(false);
    document.addEventListener('mousedown', onDoc);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDoc);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  if (visible.length === 0) return null;

  return (
    <div className="menu" ref={ref} onClick={(e) => e.stopPropagation()}>
      <IconBtn label={label} aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen((o) => !o)}>
        <IconMore />
      </IconBtn>
      {open && (
        <div className="menu-pop" role="menu">
          {visible.map((i) => (
            <button
              key={i.label}
              type="button"
              role="menuitem"
              className={i.danger ? 'danger' : ''}
              onClick={() => {
                setOpen(false);
                i.onSelect();
              }}
            >
              {i.label}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

// ------------------------------------------------------------------ Toasts

interface ToastItem {
  id: number;
  message: ReactNode;
  tone: 'success' | 'danger';
}

const ToastContext = createContext<(message: ReactNode, tone?: 'success' | 'danger') => void>(() => {});

export function useToast() {
  return useContext(ToastContext);
}

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<ToastItem[]>([]);
  const idRef = useRef(0);

  const push = useCallback((message: ReactNode, tone: 'success' | 'danger' = 'success') => {
    const id = ++idRef.current;
    setToasts((t) => [...t.slice(-2), { id, message, tone }]);
    setTimeout(() => setToasts((t) => t.filter((x) => x.id !== id)), 4500);
  }, []);

  return (
    <ToastContext.Provider value={push}>
      {children}
      <div className="toast-stack" aria-live="polite" role="status">
        {toasts.map((t) => (
          <div className={`toast ${t.tone === 'danger' ? 'toast-danger' : ''}`} key={t.id}>
            <span className="check">{t.tone === 'danger' ? <IconX /> : <IconCheck />}</span>
            {t.message}
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}

// ------------------------------------------------------------------ Avatar / KV

export function Avatar({
  name,
  email,
  size,
  pending,
}: {
  name?: string | null;
  email?: string | null;
  size?: number;
  pending?: boolean;
}) {
  const key = email || name || '?';
  const style = size ? { width: size, height: size, fontSize: Math.round(size * 0.36) } : undefined;
  if (pending) {
    return (
      <span className="avatar avatar-pending" style={style} aria-hidden="true">
        ?
      </span>
    );
  }
  return (
    <span className={`avatar ${avatarClass(key)}`} style={style} aria-hidden="true">
      {initials(name, email)}
    </span>
  );
}

export function KV({ items }: { items: [string, ReactNode][] }) {
  return (
    <dl className="kv">
      {items.map(([k, v]) => (
        <div key={k} style={{ display: 'contents' }}>
          <dt>{k}</dt>
          <dd>{v ?? '—'}</dd>
        </div>
      ))}
    </dl>
  );
}
