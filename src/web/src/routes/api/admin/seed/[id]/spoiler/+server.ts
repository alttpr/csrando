import { error, type RequestHandler } from "@sveltejs/kit";
import { requireAdmin, requireSessionUser } from "$lib/server/auth-guards";
import { db } from "$lib/server/db";
import { seeds } from "$lib/server/db/schema";
import { eq, sql } from "drizzle-orm";
import { decodeJsonColumnText } from "$lib/server/db/compression";

export const GET: RequestHandler = async ({ params, locals }) => {
  requireSessionUser(locals);
  requireAdmin(locals);

  const seedId = params.id;
  if (!seedId) {
    throw error(400, { message: "Seed ID is required" });
  }

  const [seed] = await db
    .select({
      id: seeds.id,
      spoilerLog: sql<Buffer | string | null>`${seeds.spoilerLog}`,
    })
    .from(seeds)
    .where(eq(seeds.id, seedId))
    .limit(1);

  if (!seed) {
    throw error(404, { message: "Seed not found" });
  }

  return new Response(
    `{"id":${JSON.stringify(seed.id)},"spoilerLog":${decodeJsonColumnText(seed.spoilerLog) ?? "null"}}`,
    { headers: { "content-type": "application/json" } },
  );
};
