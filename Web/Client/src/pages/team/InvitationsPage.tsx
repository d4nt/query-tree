// Invitations received by the signed-in user: accept / decline (brief §6).
import { useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { endpoints } from '../../lib/api';
import { accessChanged, qk } from '../../lib/queries';
import { useApp, usePageTitle } from '../../state/session';
import { Avatar, Badge, Button, ConfirmDialog, EmptyState, ErrorAlert, Loading, useToast } from '../../components/ui';
import { IconMail } from '../../components/icons';
import { ROLE_LABELS } from '../../lib/util';
import { useState } from 'react';

export function InvitationsPage() {
  usePageTitle('Invitations');
  return (
    <main className="page page-narrow">
      <div className="page-head">
        <div className="grow">
          <h1>Invitations</h1>
          <p className="subtitle">Invitations to join other organisations or use their databases.</p>
        </div>
      </div>
      <div className="card">
        <div className="card-body" style={{ padding: '6px 18px 12px' }}>
          <ReceivedInvitations />
        </div>
      </div>
    </main>
  );
}

export function ReceivedInvitations({ compact }: { compact?: boolean }) {
  const qc = useQueryClient();
  const toast = useToast();
  const navigate = useNavigate();
  const { sessionChanged } = useApp();
  const inv = useQuery({ queryKey: qk.invitations, queryFn: endpoints.invitations });
  const [joining, setJoining] = useState<{ id: number; name: string } | null>(null);

  const refresh = () => {
    qc.invalidateQueries({ queryKey: qk.invitations });
    accessChanged(qc);
  };

  const acceptOrg = useMutation({
    mutationFn: (id: number) => endpoints.acceptOrgInvite(id),
    onSuccess: async () => {
      setJoining(null);
      // Organisation changed: everything cached belongs to the old one.
      await sessionChanged();
      toast('You have joined the organisation');
      navigate('/');
    },
  });
  const declineOrg = useMutation({ mutationFn: (id: number) => endpoints.declineOrgInvite(id), onSuccess: () => { refresh(); toast('Invitation declined'); } });
  const acceptDb = useMutation({ mutationFn: (id: number) => endpoints.acceptDbInvite(id), onSuccess: () => { refresh(); toast('Database added to your list'); } });
  const declineDb = useMutation({ mutationFn: (id: number) => endpoints.declineDbInvite(id), onSuccess: () => { refresh(); toast('Invitation declined'); } });

  if (inv.isPending) return <Loading />;
  if (inv.isError) return <ErrorAlert error={inv.error} />;
  const { organisations, databases } = inv.data;
  const mutationError = declineOrg.error ?? acceptDb.error ?? declineDb.error;

  if (organisations.length === 0 && databases.length === 0) {
    return compact ? (
      <p className="faint" style={{ fontSize: 12.5, padding: '10px 0' }}>You have no invitations.</p>
    ) : (
      <EmptyState icon={<IconMail />} title="No invitations">
        When someone invites you to their organisation or one of their databases, it will appear here.
      </EmptyState>
    );
  }

  return (
    <>
      {mutationError != null && <div style={{ margin: '10px 0' }}><ErrorAlert error={mutationError} /></div>}
      {organisations.map((o) => (
        <div className="inv-row" key={`o${o.id}`}>
          <Avatar email={o.invitedByEmail} name={null} />
          <div className="inv-mail">
            <div className="to">Join {o.organisationName || 'an organisation'}</div>
            <div className="via">From {o.invitedByEmail || 'a team member'} · organisation member (full access)</div>
          </div>
          <Button variant="primary" size="sm" onClick={() => setJoining({ id: o.id, name: o.organisationName })}>
            Accept
          </Button>
          <Button variant="ghost" size="sm" onClick={() => declineOrg.mutate(o.id)} loading={declineOrg.isPending && declineOrg.variables === o.id}>
            Decline
          </Button>
        </div>
      ))}
      {databases.map((d) => (
        <div className="inv-row" key={`d${d.databaseId}`}>
          <Avatar pending />
          <div className="inv-mail">
            <div className="to">Access to {d.databaseName}</div>
            <div className="via">
              Role: <Badge>{ROLE_LABELS[d.accessType] ?? d.accessType}</Badge>
            </div>
          </div>
          <Button variant="primary" size="sm" onClick={() => acceptDb.mutate(d.databaseId)} loading={acceptDb.isPending && acceptDb.variables === d.databaseId}>
            Accept
          </Button>
          <Button variant="ghost" size="sm" onClick={() => declineDb.mutate(d.databaseId)} loading={declineDb.isPending && declineDb.variables === d.databaseId}>
            Decline
          </Button>
        </div>
      ))}
      {joining && (
        <ConfirmDialog
          title={`Join ${joining.name || 'this organisation'}?`}
          message={
            <>
              You'll move to <strong>{joining.name}</strong> and see its databases and reports. If you're the only member of your current organisation,
              its databases move with you; otherwise you leave them behind. Other pending organisation invitations will be declined.
            </>
          }
          confirmLabel="Join organisation"
          danger={false}
          loading={acceptOrg.isPending}
          error={acceptOrg.error}
          onConfirm={() => acceptOrg.mutate(joining.id)}
          onClose={() => setJoining(null)}
        />
      )}
    </>
  );
}
