/** Quick-launch shortcuts; keep in sync with BydShare.Core AppCatalog and the sender manifest queries. */

export interface AppShortcut {
  label: string;
  packages: readonly string[];
}

export interface ResolvedApp {
  label: string;
  package: string;
}

export const KNOWN_APPS: readonly AppShortcut[] = [
  { label: 'Google Mapy', packages: ['com.google.android.apps.maps'] },
  { label: 'Waze', packages: ['com.waze'] },
  { label: 'YouTube', packages: ['com.google.android.youtube'] },
  { label: 'Spotify', packages: ['com.spotify.music'] },
  { label: 'Telefón', packages: ['com.google.android.dialer', 'com.android.dialer', 'com.samsung.android.dialer', 'com.oneplus.dialer'] },
];

/** The shortcuts whose app is installed on the phone, with the package to launch (catalog order). */
export function resolveApps(installed: readonly string[]): ResolvedApp[] {
  const set = new Set(installed);
  const result: ResolvedApp[] = [];
  for (const app of KNOWN_APPS) {
    const pkg = app.packages.find((p) => set.has(p));
    if (pkg) result.push({ label: app.label, package: pkg });
  }
  return result;
}
