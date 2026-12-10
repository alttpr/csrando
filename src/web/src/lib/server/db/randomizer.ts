import { db } from "$lib/server/db";
import { and, desc, eq } from "drizzle-orm";
import { randomizerVersions, seeds } from "./schema";
import type {
  ActiveRandomizerVersions,
  RandomizerVersionSummary,
} from "$lib/config/version-info";

export async function getActiveRandomizerVersion() {
  const rows = await db
    .select()
    .from(randomizerVersions)
    .where(eq(randomizerVersions.isActive, true))
    .orderBy(desc(randomizerVersions.createdAt))
    .limit(1);
  return rows[0] || null;
}

export async function getActiveRandomizerVersionFor(randomizerId: string) {
  const rid = (randomizerId || "").toLowerCase();
  try {
    const rows = await db
      .select()
      .from(randomizerVersions)
      .where(
        and(
          eq(randomizerVersions.isActive, true),
          eq(randomizerVersions.randomizerId, rid),
        ),
      )
      .orderBy(desc(randomizerVersions.createdAt))
      .limit(1);
    if (rows[0]) return rows[0];
  } catch (e) {
    const msg = String(e || "");
    if (!msg.includes("no such column")) throw e;
    // If column doesn't exist (pre-migration), fall through
  }
  return await getActiveRandomizerVersion();
}

function toIsoOrNull(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  const date =
    value instanceof Date
      ? value
      : typeof value === "string" || typeof value === "number"
        ? new Date(value)
        : null;
  if (!date || Number.isNaN(date.getTime())) return null;
  return date.toISOString();
}

/**
 * Summaries of every active version, grouped so the config page can show
 * which version a seed would be generated with. Selects only the small
 * columns: the metadata snapshot and base patch are large.
 */
export async function listActiveRandomizerVersions(): Promise<ActiveRandomizerVersions> {
  const rows = await db
    .select({
      id: randomizerVersions.id,
      randomizerId: randomizerVersions.randomizerId,
      versionTag: randomizerVersions.versionTag,
      gitCommitHash: randomizerVersions.gitCommitHash,
      buildDate: randomizerVersions.buildDate,
    })
    .from(randomizerVersions)
    .where(eq(randomizerVersions.isActive, true))
    .orderBy(desc(randomizerVersions.createdAt));

  const result: ActiveRandomizerVersions = { byRandomizer: {}, fallback: null };
  for (const row of rows) {
    const summary: RandomizerVersionSummary = {
      id: row.id,
      randomizerId: row.randomizerId ?? null,
      versionTag: row.versionTag,
      gitCommitHash: row.gitCommitHash ?? null,
      buildDate: toIsoOrNull(row.buildDate),
    };
    // Rows are newest first, so the first seen per key wins.
    result.fallback ??= summary;
    // Keyed verbatim: generation matches the stored id exactly against the
    // lowercased Game target (ids are normalized on version creation).
    const key = row.randomizerId;
    if (key && !result.byRandomizer[key]) result.byRandomizer[key] = summary;
  }
  return result;
}

export async function getRandomizerVersionBySeedId(seedId: string) {
  const rows = await db
    .select({
      versionId: seeds.randomizerVersionId,
    })
    .from(seeds)
    .where(eq(seeds.id, seedId))
    .limit(1);
  const versionId = rows[0]?.versionId;
  if (!versionId) return null;
  const v = await db
    .select()
    .from(randomizerVersions)
    .where(eq(randomizerVersions.id, versionId))
    .limit(1);
  return v[0] || null;
}
