import { eq, sql } from "drizzle-orm";
import { db } from "$lib/server/db";
import { seeds } from "$lib/server/db/schema";

export type SeedIdResolution =
  | { kind: "found"; id: string }
  | { kind: "not-found" }
  | { kind: "ambiguous"; candidates: string[] };

/**
 * Resolve a seed id typed or pasted by a user. Ids are case-sensitive random
 * strings, which is unforgiving when they arrive retyped or lower-cased by a
 * chat client; an exact match wins, otherwise a case-insensitive match is
 * accepted when it is the only one. Several case-insensitive matches cannot be
 * told apart without the exact spelling, so that is reported instead of
 * guessing.
 */
export async function resolveSeedId(
  requestedId: string,
): Promise<SeedIdResolution> {
  const exact = await db
    .select({ id: seeds.id })
    .from(seeds)
    .where(eq(seeds.id, requestedId))
    .limit(1);
  if (exact.length > 0) return { kind: "found", id: exact[0].id };

  const candidates = await db
    .select({ id: seeds.id })
    .from(seeds)
    .where(sql`lower(${seeds.id}) = lower(${requestedId})`)
    .limit(2);
  if (candidates.length === 1) return { kind: "found", id: candidates[0].id };
  if (candidates.length === 0) return { kind: "not-found" };
  return { kind: "ambiguous", candidates: candidates.map((c) => c.id) };
}
