// "My team" (design: team.html): members × per-database permissions, invite flow,
// pending / received invitations, remove-member confirmation.
import { useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints } from '../../lib/api';
import type { AccessType, ConnectionSummary, Member } from '../../lib/types';
import { usePageTitle, useSession } from '../../state/session';
import { Avatar, Badge, Button, ConfirmDialog, ErrorAlert, Field, Input, Loading, Modal, Select, Tabs, Toggle, useToast } from '../../components/ui';
import { IconEdit, IconMail, IconShield, IconTeam } from '../../components/icons';
import { EMAIL_RE, ROLE_DESCRIPTIONS, ROLE_LABELS, ROLE_PERM_CLASS, shortEmail } from '../../lib/util';
import { ReceivedInvitations } from './InvitationsPage';

const ACCESS: AccessType[] = ['admin', 'reportBuilder', 'reportViewer'];

export function TeamPage() {
  usePageTitle('My team');
  const { user, organisation } = useSession();
  const qc = useQueryClient();
  const toast = useToast();
  const [params] = useSearchParams();

  const members = useQuery({ queryKey: ['members'], queryFn: endpoints.members });
  const conns = useQuery({ queryKey: ['connections'], queryFn: endpoints.listConnections });
  const org = useQuery({ queryKey: ['organisation'], queryFn: endpoints.organisation });
  const [removing, setRemoving] = useState<Member | null>(null);
  const [renaming, setRenaming] = useState(false);
  const [invTab, setInvTab] = useState<'pending' | 'received'>('pending');

  // Columns: databases owned by this organisation.
  const orgDbs: ConnectionSummary[] = useMemo(
    () => (conns.data ?? []).filter((c) => !c.organisationName || c.organisationName === (org.data?.name ?? organisation.name)),
    [conns.data, org.data, organisation.name]
  );

  const active = (members.data ?? []).filter((m) => m.status === 'active');
  const pending = (members.data ?? []).filter((m) => m.status === 'pending');
  const admins = active.filter((m) => m.isOrganisationAdmin).length;

  const updateMember = useMutation({
    mutationFn: ({ m, dbId, access }: { m: Member; dbId: number; access: AccessType | 'none' }) => {
      const perms = orgDbs
        .map((d) => {
          const current = m.permissions.find((p) => p.databaseId === d.id)?.accessType;
          const next = d.id === dbId ? access : current;
          return next && next !== 'none' ? { databaseId: d.id, accessType: next } : null;
        })
        .filter(Boolean) as { databaseId: number; accessType: string }[];
      return endpoints.updateMember(m.email, { email: m.email, isOrganisationAdmin: false, databasePermissions: perms });
    },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['members'] });
      qc.invalidateQueries({ queryKey: ['connection-users'] });
      toast('Permissions updated');
    },
    onError: (e) => toast(e instanceof Error ? e.message : 'Could not update permissions', 'danger'),
  });

  const remove = useMutation({
    mutationFn: (m: Member) => endpoints.removeMember(m.email),
    onSuccess: (_r, m) => {
      qc.invalidateQueries({ queryKey: ['members'] });
      qc.invalidateQueries({ queryKey: ['organisation'] });
      qc.invalidateQueries({ queryKey: ['connection-users'] });
      toast(m.status === 'pending' ? `Revoked the invitation for ${m.email}` : `Removed ${m.email}`);
      setRemoving(null);
    },
  });

  const resend = useMutation({
    mutationFn: (m: Member) =>
      endpoints.invite({
        email: m.email,
        isOrganisationAdmin: m.isOrganisationAdmin,
        databasePermissions: m.isOrganisationAdmin ? null : m.permissions,
      }),
    onSuccess: (r, m) => (r?.emailSent === false ? toast(`The email to ${m.email} couldn't be sent — check the mail settings.`, 'danger') : toast(`Invitation re-sent to ${m.email}`)),
    onError: (e) => toast(e instanceof Error ? e.message : 'Could not resend', 'danger'),
  });

  const isMe = (m: Member) => m.email.toLowerCase() === user.email.toLowerCase();

  return (
    <main className="page">
      <div className="page-head">
        <div className="grow">
          <h1>My team</h1>
          <p className="subtitle">
            <strong>{org.data?.name || organisation.name || 'Your organisation'}</strong>
            {members.data && (
              <>
                {' '}
                — {active.length} member{active.length === 1 ? '' : 's'} · {admins} organisation admin{admins === 1 ? '' : 's'}.
              </>
            )}{' '}
            Access per database is also managed on each connection's Users tab.
          </p>
        </div>
        <Button icon={<IconEdit />} onClick={() => setRenaming(true)}>
          Rename organisation
        </Button>
        <Link className="btn btn-secondary" to="/invitations">
          <IconMail /> View invitations
        </Link>
      </div>

      <div className="grid team-layout">
        {/* Members */}
        <div className="card">
          <div className="card-head">
            <h2 className="card-title">Members</h2>
            <span className="faint" style={{ fontSize: 12 }}>{active.length}</span>
            <span className="spacer" />
            <Badge tone="primary">
              <IconShield /> Organisation admin
            </Badge>
          </div>
          {(members.isPending || conns.isPending) && <div style={{ padding: 16 }}><Loading /></div>}
          {members.isError && <div style={{ padding: 16 }}><ErrorAlert error={members.error} /></div>}
          {members.data && conns.data && (
            <div className="table-wrap">
              <table className="tbl">
                <thead>
                  <tr>
                    <th>Member</th>
                    {orgDbs.map((d) => (
                      <th key={d.id}>
                        <Link to={`/databases/${d.id}?tab=users`} style={{ color: 'inherit' }}>
                          {d.name}
                        </Link>
                      </th>
                    ))}
                    <th style={{ width: 110 }} aria-label="Actions" />
                  </tr>
                </thead>
                <tbody>
                  {active.map((m) => (
                    <tr key={m.email}>
                      <td>
                        <span className="member-cell">
                          <Avatar name={m.name} email={m.email} />
                          <span className="who">
                            {isMe(m) ? <strong>you</strong> : <strong>{m.name ?? shortEmail(m.email)}</strong>}
                            {m.isOrganisationAdmin && (
                              <Badge tone="primary">
                                Org admin
                              </Badge>
                            )}
                            <div className="faint" style={{ fontSize: 11.5 }} title={m.email}>
                              {shortEmail(m.email, 30)}
                            </div>
                          </span>
                        </span>
                      </td>
                      {orgDbs.map((d) => (
                        <td key={d.id}>
                          <PermCell member={m} dbId={d.id} dbName={d.name} editable={!m.isOrganisationAdmin && !isMe(m)} onChange={(access) => updateMember.mutate({ m, dbId: d.id, access })} />
                        </td>
                      ))}
                      <td style={{ textAlign: 'right' }}>
                        {!isMe(m) && (
                          <Button variant="ghost" size="sm" onClick={() => setRemoving(m)}>
                            Remove
                          </Button>
                        )}
                      </td>
                    </tr>
                  ))}
                  {active.length === 0 && (
                    <tr>
                      <td colSpan={orgDbs.length + 2} className="faint">No members yet.</td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          )}
          <div className="faint" style={{ fontSize: 12, padding: '12px 16px', borderTop: '1px solid var(--border)', lineHeight: 2 }}>
            Permissions: <span className="perm perm-admin" style={{ fontSize: 11 }}>Admin</span> {ROLE_DESCRIPTIONS.admin} ·{' '}
            <span className="perm perm-builder" style={{ fontSize: 11 }}>Builder</span> {ROLE_DESCRIPTIONS.reportBuilder} ·{' '}
            <span className="perm perm-viewer" style={{ fontSize: 11 }}>Viewer</span> {ROLE_DESCRIPTIONS.reportViewer} ·{' '}
            <span className="perm perm-none" style={{ fontSize: 11 }}>no access</span> invisible to that database. Organisation admins have full access to every database.
          </div>
        </div>

        {/* Invite + invitations */}
        <div>
          <InviteCard databases={orgDbs} autoFocus={params.get('invite') === '1'} orgName={org.data?.name || organisation.name || 'your organisation'} />

          <div className="card">
            <div className="card-head">
              <h2 className="card-title">Invitations</h2>
              <span className="spacer" />
              <Tabs
                pill
                label="Invitations"
                active={invTab}
                onChange={setInvTab}
                tabs={[
                  { id: 'pending', label: `Pending${pending.length ? ` (${pending.length})` : ''}` },
                  { id: 'received', label: 'Received' },
                ]}
              />
            </div>
            <div className="card-body" style={{ padding: '6px 16px 12px' }}>
              {invTab === 'pending' &&
                (pending.length === 0 ? (
                  <p className="faint" style={{ fontSize: 12.5, padding: '10px 0' }}>No invitations waiting to be accepted.</p>
                ) : (
                  pending.map((m) => (
                    <div className="inv-row" key={m.email}>
                      <Avatar pending />
                      <div className="inv-mail">
                        <div className="to" title={m.email}>{m.email}</div>
                        <div className="via">
                          {m.isOrganisationAdmin ? 'to join the organisation' : `access to ${m.permissions.length} database${m.permissions.length === 1 ? '' : 's'}`}
                        </div>
                      </div>
                      <Button variant="ghost" size="sm" onClick={() => resend.mutate(m)} loading={resend.isPending && resend.variables?.email === m.email}>
                        Resend
                      </Button>
                      <Button variant="ghost" size="sm" className="text-danger" onClick={() => setRemoving(m)}>
                        Revoke
                      </Button>
                    </div>
                  ))
                ))}
              {invTab === 'received' && <ReceivedInvitations compact />}
            </div>
          </div>
        </div>
      </div>

      {removing && (
        <ConfirmDialog
          title={removing.status === 'pending' ? `Revoke the invitation for ${removing.email}?` : `Remove ${removing.name ?? removing.email}?`}
          message={
            removing.status === 'pending' ? (
              'The invitation link will stop working. You can invite them again later.'
            ) : (
              <>
                They will immediately lose access to <strong>all</strong> of this organisation's databases and reports. Reports they created remain.
                This can't be undone — they'd need a new invitation.
              </>
            )
          }
          confirmLabel={removing.status === 'pending' ? 'Revoke invitation' : 'Remove member'}
          loading={remove.isPending}
          error={remove.error}
          onConfirm={() => remove.mutate(removing)}
          onClose={() => setRemoving(null)}
        />
      )}
      {renaming && <RenameOrgDialog current={org.data?.name ?? organisation.name ?? ''} onClose={() => setRenaming(false)} />}
    </main>
  );
}

function PermCell({ member, dbId, dbName, editable, onChange }: { member: Member; dbId: number; dbName: string; editable: boolean; onChange: (a: AccessType | 'none') => void }) {
  if (member.isOrganisationAdmin) return <span className="perm perm-admin">Admin</span>;
  const access = (member.permissions.find((p) => p.databaseId === dbId)?.accessType as AccessType | undefined) ?? 'none';
  const cls = access === 'none' ? 'perm-none' : ROLE_PERM_CLASS[access];
  if (!editable) return <span className={`perm ${cls}`}>{access === 'none' ? 'no access' : ROLE_LABELS[access]}</span>;
  return (
    <span className={`perm ${cls}`}>
      <select className="perm-select" value={access} onChange={(e) => onChange(e.target.value as AccessType | 'none')} aria-label={`${member.email} on ${dbName}`}>
        {ACCESS.map((a) => (
          <option key={a} value={a}>
            {ROLE_LABELS[a]}
          </option>
        ))}
        <option value="none">no access</option>
      </select>
    </span>
  );
}

function InviteCard({ databases, autoFocus, orgName }: { databases: ConnectionSummary[]; autoFocus: boolean; orgName: string }) {
  const qc = useQueryClient();
  const toast = useToast();
  const [email, setEmail] = useState('');
  const [asMember, setAsMember] = useState(true);
  const [perms, setPerms] = useState<Record<number, AccessType | ''>>({});
  const [error, setError] = useState<string | null>(null);

  const invite = useMutation({
    mutationFn: () =>
      endpoints.invite({
        email: email.trim(),
        isOrganisationAdmin: asMember,
        databasePermissions: asMember
          ? null
          : Object.entries(perms)
              .filter(([, v]) => v)
              .map(([k, v]) => ({ databaseId: Number(k), accessType: v as string })),
      }),
    onSuccess: (r) => {
      qc.invalidateQueries({ queryKey: ['members'] });
      if (r?.emailSent === false) toast(`Invited ${email.trim()}, but the invitation email couldn't be sent (check the mail settings). They can still sign up with this address.`, 'danger');
      else toast(`Invitation sent to ${email.trim()}`);
      setEmail('');
      setPerms({});
    },
    onError: (e) => setError(e instanceof ApiError ? e.message : 'Could not send the invitation.'),
  });

  function submit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    if (!EMAIL_RE.test(email.trim())) return setError('Enter a valid email address.');
    if (!asMember && !Object.values(perms).some(Boolean)) return setError('Give them access to at least one database, or invite them as an organisation member.');
    invite.mutate();
  }

  return (
    <form className="card" style={{ marginBottom: 16 }} onSubmit={submit} noValidate>
      <div className="card-head">
        <h2 className="card-title">Invite a member</h2>
      </div>
      <div className="card-body">
        <Field label="Email address" error={error ?? undefined} hint={<>They get a link to register and join <strong>{orgName}</strong>.</>}>
          {(id) => (
            <div className="invite-inputs">
              <Input id={id} type="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="new.colleague@company.com" invalid={!!error} autoFocus={autoFocus} />
              <Button type="submit" variant="primary" loading={invite.isPending} style={{ flexShrink: 0 }}>
                Send invite
              </Button>
            </div>
          )}
        </Field>
        <div className="field" style={{ marginBottom: asMember ? 0 : 12 }}>
          <label htmlFor="invite-as-member">Organisation member (can set up databases)</label>
          <Toggle id="invite-as-member" checked={asMember} onChange={setAsMember} label="Invite as organisation member" />
          <span className="hint">
            {asMember
              ? 'Full access to every database and can connect new ones — ideal for asking a technical colleague to set up a connection.'
              : 'Only the databases you choose below, with the role you pick.'}
          </span>
        </div>
        {!asMember && (
          <div>
            {databases.length === 0 && <p className="faint" style={{ fontSize: 12.5 }}>Your organisation has no databases yet — invite them as a member instead.</p>}
            {databases.map((d) => (
              <div className="db-perm-row" key={d.id}>
                <span>{d.name}</span>
                <Select style={{ width: 'auto', padding: '4px 8px', fontSize: 12.5 }} value={perms[d.id] ?? ''} onChange={(e) => setPerms((p) => ({ ...p, [d.id]: e.target.value as AccessType | '' }))} aria-label={`Access to ${d.name}`}>
                  <option value="">No access</option>
                  {ACCESS.map((a) => (
                    <option key={a} value={a}>
                      {ROLE_LABELS[a]}
                    </option>
                  ))}
                </Select>
              </div>
            ))}
          </div>
        )}
      </div>
    </form>
  );
}

function RenameOrgDialog({ current, onClose }: { current: string; onClose: () => void }) {
  const [name, setName] = useState(current);
  const qc = useQueryClient();
  const toast = useToast();
  const save = useMutation({
    mutationFn: () => endpoints.updateOrganisation(name.trim()),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['organisation'] });
      qc.invalidateQueries({ queryKey: ['session'] });
      qc.invalidateQueries({ queryKey: ['connections'] });
      toast('Organisation renamed');
      onClose();
    },
  });
  return (
    <Modal
      title="Rename organisation"
      icon={<IconTeam />}
      onClose={onClose}
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button variant="primary" onClick={() => save.mutate()} loading={save.isPending} disabled={!name.trim()}>
            Save
          </Button>
        </>
      }
    >
      {save.error != null && <div className="mb-16"><ErrorAlert error={save.error} /></div>}
      <Field label="Organisation name">{(id) => <Input id={id} value={name} onChange={(e) => setName(e.target.value)} />}</Field>
    </Modal>
  );
}

