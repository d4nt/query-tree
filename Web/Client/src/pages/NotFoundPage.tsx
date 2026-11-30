import { usePageTitle } from '../state/session';
import { ButtonLink, EmptyState } from '../components/ui';
import { IconSearch } from '../components/icons';

export function NotFoundPage() {
  usePageTitle('Not found');
  return (
    <main className="page">
      <div className="card card-pad">
        <EmptyState icon={<IconSearch />} title="Page not found" action={<ButtonLink to="/" variant="primary">Go to my databases</ButtonLink>}>
          This page doesn't exist, or you don't have access to it.
        </EmptyState>
      </div>
    </main>
  );
}
