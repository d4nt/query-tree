// Links made by the pre-SPA UI (stored in old scheduled emails) → SPA routes.
// Keep in step with Web/Api/SpaLinks.cs (UpgradeLegacyLink) and the routes in App.tsx.

/** The SPA route for `/Queries/Details/:id` (also under `/legacy`), or null when the id isn't a report id. */
export function legacyReportRoute(id: string | undefined): string | null {
  return id && /^\d{1,9}$/.test(id) ? `/reports/${Number(id)}` : null;
}
