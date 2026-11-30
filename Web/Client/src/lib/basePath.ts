// Where the app is hosted: "" at the site root, or e.g. "/reports" when ASP.NET Core runs
// under a sub-folder (Customization:BaseUri). The server writes it into index.html as
// <base href="/reports/"> (Web/Api/SpaIndex.cs); the Vite dev server has no <base>, so "".
//
// Router paths stay root-relative ("/databases/42", via the router's basename); anything
// that leaves the router (fetch, downloads, the legacy UI, configured asset URLs) goes
// through appUrl().

function readBasePath(): string {
  if (typeof document === 'undefined') return '';
  const href = document.querySelector('base')?.getAttribute('href');
  if (!href) return '';
  return new URL(href, window.location.origin).pathname.replace(/\/+$/, '');
}

export const BASE_PATH = readBasePath();

/** Prefixes an app-root path ("/api/v1/…") with the base path; absolute URLs pass through. */
export function appUrl(path: string, base: string = BASE_PATH): string {
  if (/^([a-z][a-z0-9+.-]*:|\/\/)/i.test(path)) return path;
  return base + (path.startsWith('/') ? path : `/${path}`);
}
