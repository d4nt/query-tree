import { cpSync, mkdirSync, rmSync, existsSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

// Copies the Vite build output into the ASP.NET Core wwwroot folder so the
// SPA is served same-origin by the backend (production layout).
const here = dirname(fileURLToPath(import.meta.url));
const dist = join(here, '..', 'dist');
const wwwroot = join(here, '..', '..', 'wwwroot');

if (!existsSync(dist)) {
  console.error('dist/ not found — run `vite build` first.');
  process.exit(1);
}

mkdirSync(wwwroot, { recursive: true });

// Remove the previous SPA build (index.html + hashed assets) but keep the
// legacy UI assets (css/, js/, images/, fonts/, partials/) intact.
rmSync(join(wwwroot, 'index.html'), { force: true });
rmSync(join(wwwroot, 'assets'), { recursive: true, force: true });

cpSync(dist, wwwroot, { recursive: true });
console.log(`Copied ${dist} -> ${wwwroot}`);
