// Active randomizer version summaries shown on the config page before a seed
// is generated. Mirrors the server-side selection in
// getActiveRandomizerVersionFor (lib/server/db/randomizer.ts): the newest
// active version for the randomizer id, else the newest active version of
// any randomizer.

export interface RandomizerVersionSummary {
  id: string;
  randomizerId: string | null;
  versionTag: string;
  gitCommitHash: string | null;
  // ISO-8601, or null when the version has no recorded build date.
  buildDate: string | null;
}

export interface ActiveRandomizerVersions {
  // Newest active version per (lowercased) randomizer id.
  byRandomizer: Record<string, RandomizerVersionSummary>;
  // Newest active version overall; used when a randomizer has none.
  fallback: RandomizerVersionSummary | null;
}

export function pickActiveVersion(
  versions: ActiveRandomizerVersions | null | undefined,
  randomizerId: string | null,
): RandomizerVersionSummary | null {
  if (!versions || randomizerId === null) return null;
  return versions.byRandomizer[randomizerId.toLowerCase()] ?? versions.fallback;
}
