// Schedule & email distribution dialog (design: report.html, modal).
import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints } from '../../lib/api';
import type { Frequency, Schedule } from '../../lib/types';
import { Alert, Button, ErrorAlert, Field, Input, Loading, Modal, Segmented, Select, useToast } from '../../components/ui';
import { IconCalendar, IconCheckCircle, IconMail } from '../../components/icons';
import { EMAIL_RE, formatDateTime, parseEmails } from '../../lib/util';

const DAYS = ['monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday', 'sunday'];
const cap = (s: string) => s[0].toUpperCase() + s.slice(1);
const ordinal = (n: number) => `${n}${n % 10 === 1 && n !== 11 ? 'st' : n % 10 === 2 && n !== 12 ? 'nd' : n % 10 === 3 && n !== 13 ? 'rd' : 'th'}`;

export function describeSchedule(s: Schedule): string {
  const time = s.time ?? '';
  if (s.frequency === 'daily') return `Daily · ${time}`;
  if (s.frequency === 'weekly') return `Weekly · ${cap(s.dayOfWeek ?? 'monday')}s · ${time}`;
  if (s.frequency === 'monthly') return `Monthly · ${ordinal(s.dayOfMonth ?? 1)} of the month · ${time}`;
  return 'Not scheduled';
}

export function ScheduleModal({
  queryId,
  reportName,
  connectionName,
  onClose,
}: {
  queryId: number;
  reportName: string;
  connectionName: string;
  onClose: () => void;
}) {
  const qc = useQueryClient();
  const toast = useToast();
  const existing = useQuery({
    queryKey: ['schedule', queryId],
    queryFn: async () => {
      try {
        return await endpoints.getSchedule(queryId);
      } catch (e) {
        if (e instanceof ApiError && e.status === 404) return null; // not scheduled yet
        throw e;
      }
    },
  });

  const [frequency, setFrequency] = useState<Exclude<Frequency, 'none'>>('weekly');
  const [day, setDay] = useState('monday');
  const [dayOfMonth, setDayOfMonth] = useState(1);
  const [time, setTime] = useState('08:00');
  const [recipients, setRecipients] = useState<string[]>([]);
  const [draft, setDraft] = useState('');
  const [errors, setErrors] = useState<Record<string, string>>({});
  const inputRef = useRef<HTMLInputElement>(null);
  const loaded = useRef(false);

  useEffect(() => {
    if (loaded.current || existing.isPending) return;
    loaded.current = true;
    const s = existing.data;
    if (s && s.frequency !== 'none') {
      setFrequency(s.frequency as Exclude<Frequency, 'none'>);
      if (s.dayOfWeek) setDay(s.dayOfWeek);
      if (s.dayOfMonth) setDayOfMonth(s.dayOfMonth);
      if (s.time) setTime(s.time);
      setRecipients(parseEmails(s.recipients));
    }
  }, [existing.isPending, existing.data]);

  function commitDraft(text: string = draft): string[] {
    const added = parseEmails(text);
    if (added.length === 0) return recipients;
    const next = [...recipients, ...added.filter((a) => !recipients.some((r) => r.toLowerCase() === a.toLowerCase()))];
    setRecipients(next);
    setDraft('');
    setErrors((e) => ({ ...e, recipients: '' }));
    return next;
  }

  const invalidate = () => {
    qc.invalidateQueries({ queryKey: ['schedule', queryId] });
    qc.invalidateQueries({ queryKey: ['query', queryId] });
    qc.invalidateQueries({ queryKey: ['queries'] });
    qc.invalidateQueries({ queryKey: ['connections'] });
  };

  const save = useMutation({
    mutationFn: (list: string[]) =>
      endpoints.putSchedule(queryId, {
        frequency,
        time,
        dayOfWeek: frequency === 'weekly' ? day : null,
        dayOfMonth: frequency === 'monthly' ? dayOfMonth : null,
        recipients: list.join(', '),
      }),
    onSuccess: () => {
      invalidate();
      toast(`“${reportName}” will be emailed ${frequency === 'daily' ? 'every day' : frequency === 'weekly' ? `every ${cap(day)}` : `on the ${ordinal(dayOfMonth)} of each month`} at ${time}`);
      onClose();
    },
  });

  const remove = useMutation({
    mutationFn: () => endpoints.removeSchedule(queryId),
    onSuccess: () => {
      invalidate();
      toast('Schedule removed');
      onClose();
    },
  });

  const test = useMutation({
    mutationFn: () => endpoints.sendTestEmail(queryId),
    onSuccess: () => toast('Test email sent to you'),
  });

  function submit() {
    const list = commitDraft();
    const e: Record<string, string> = {};
    if (!/^([01]\d|2[0-3]):[0-5]\d$/.test(time)) e.time = 'Use 24-hour time, e.g. 06:00.';
    if (list.length === 0) e.recipients = 'Add at least one recipient.';
    const bad = list.filter((r) => !EMAIL_RE.test(r));
    if (bad.length) e.recipients = `Not a valid email address: ${bad.join(', ')}`;
    setErrors(e);
    if (Object.keys(e).length === 0) save.mutate(list);
  }

  const current = existing.data && existing.data.frequency !== 'none' ? existing.data : null;
  const busy = save.isPending || remove.isPending;
  const serverError = save.error instanceof ApiError ? save.error : null;

  return (
    <Modal
      title="Schedule & email distribution"
      subtitle={`${reportName} · ${connectionName}`}
      icon={<IconCalendar />}
      onClose={onClose}
      width={580}
      footer={
        <>
          <Button variant="ghost" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button onClick={() => test.mutate()} loading={test.isPending} title="Sends this report to your own address now">
            Send test email to me
          </Button>
          <Button variant="primary" onClick={submit} loading={save.isPending} disabled={existing.isPending || remove.isPending}>
            {current ? 'Update schedule' : 'Save schedule'}
          </Button>
        </>
      }
    >
      {existing.isPending ? (
        <Loading label="Loading the current schedule…" />
      ) : existing.isError ? (
        <ErrorAlert error={existing.error} />
      ) : (
        <>
          {current && (
            <div className="schedule-current">
              <IconCheckCircle />
              <div className="grow">
                <span className="when">Currently: {describeSchedule(current)}</span>
                <div className="faint" style={{ fontSize: 12 }}>
                  {parseEmails(current.recipients).length} recipient{parseEmails(current.recipients).length === 1 ? '' : 's'}
                  {current.nextRun && <> · next send {formatDateTime(current.nextRun)}</>}
                  {current.lastRun && (
                    <>
                      {' '}· last sent {formatDateTime(current.lastRun)}
                      {current.lastRunStatus && current.lastRunStatus !== 'Succeeded' && (
                        <strong className="text-danger"> ({current.lastRunStatus.toLowerCase()})</strong>
                      )}
                    </>
                  )}
                </div>
              </div>
              <Button variant="ghost" size="sm" className="text-danger" onClick={() => remove.mutate()} loading={remove.isPending} disabled={save.isPending}>
                Remove schedule
              </Button>
            </div>
          )}
          {serverError && <div className="mb-16"><ErrorAlert error={serverError} title="The schedule wasn't saved" /></div>}
          {test.error && <div className="mb-16"><ErrorAlert error={test.error} title="Test email failed" /></div>}

          <div className="field">
            <label>Frequency</label>
            <Segmented
              label="Frequency"
              value={frequency}
              onChange={setFrequency}
              options={[
                { value: 'daily', label: 'Daily' },
                { value: 'weekly', label: 'Weekly' },
                { value: 'monthly', label: 'Monthly' },
              ]}
            />
          </div>
          <div className="select-row">
            {frequency === 'weekly' && (
              <Field label="Day of week">
                {(id) => (
                  <Select id={id} value={day} onChange={(e) => setDay(e.target.value)} className="day-input" style={{ maxWidth: 180 }}>
                    {DAYS.map((d) => (
                      <option key={d} value={d}>
                        {cap(d)}
                      </option>
                    ))}
                  </Select>
                )}
              </Field>
            )}
            {frequency === 'monthly' && (
              <Field label="Day of month" hint={dayOfMonth > 28 ? 'Months without this day are skipped.' : undefined}>
                {(id) => (
                  <Select id={id} value={dayOfMonth} onChange={(e) => setDayOfMonth(Number(e.target.value))} className="day-input">
                    {Array.from({ length: 31 }, (_, i) => i + 1).map((d) => (
                      <option key={d} value={d}>
                        {ordinal(d)}
                      </option>
                    ))}
                  </Select>
                )}
              </Field>
            )}
            {frequency === 'daily' && <div />}
            <Field label="Time (24h, server time)" error={errors.time}>
              {(id) => <Input id={id} className="time-input" value={time} onChange={(e) => setTime(e.target.value)} placeholder="06:00" invalid={!!errors.time} inputMode="numeric" />}
            </Field>
          </div>

          <Field
            label={
              <>
                Recipients <span className="hint" style={{ fontWeight: 400 }}>(comma or line separated — validated on save)</span>
              </>
            }
            error={errors.recipients}
          >
            {(id) => (
              <div className={`input recip-box ${errors.recipients ? 'invalid' : ''}`} onClick={() => inputRef.current?.focus()}>
                {recipients.length > 0 && (
                  <span className="recip-chips">
                    {recipients.map((r) => (
                      <span key={r} className={`recip ${EMAIL_RE.test(r) ? '' : 'invalid'}`}>
                        {r}
                        <button type="button" aria-label={`Remove ${r}`} onClick={() => {
                            setRecipients((list) => list.filter((x) => x !== r));
                            setErrors((e) => ({ ...e, recipients: '' }));
                          }}>
                          ×
                        </button>
                      </span>
                    ))}
                  </span>
                )}
                <input
                  id={id}
                  ref={inputRef}
                  value={draft}
                  placeholder={recipients.length ? 'add another address and press Enter…' : 'name@company.com'}
                  onChange={(e) => {
                    const v = e.target.value;
                    if (/[,;\n]$/.test(v)) commitDraft(v);
                    else setDraft(v);
                  }}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') {
                      e.preventDefault();
                      commitDraft();
                    } else if (e.key === 'Backspace' && !draft && recipients.length) {
                      setRecipients((list) => list.slice(0, -1));
                    }
                  }}
                  onBlur={() => commitDraft(draft)}
                  onPaste={(e) => {
                    const text = e.clipboardData.getData('text');
                    if (/[\s,;]/.test(text.trim())) {
                      e.preventDefault();
                      commitDraft(draft + text);
                    }
                  }}
                />
              </div>
            )}
          </Field>
          <p className="faint" style={{ fontSize: 12, display: 'flex', alignItems: 'center', gap: 6, marginTop: -8, marginBottom: 12 }}>
            <IconMail /> Each email includes the report name, a link to open it, and the full results as an Excel attachment.
          </p>
          <Alert tone="info">Saving updates the schedule immediately.</Alert>
        </>
      )}
    </Modal>
  );
}
