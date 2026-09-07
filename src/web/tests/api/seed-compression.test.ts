import { afterEach, beforeAll, describe, expect, it } from "vitest";
import Database from "better-sqlite3";
import { sql } from "drizzle-orm";
import {
  compressJson,
  decodeJsonColumn,
  decodeJsonColumnText,
  isCompressedColumnValue,
} from "$lib/server/db/compression";
import {
  compressSeedRows,
  countUncompressedSeedRows,
} from "../../tools/db-compress/compress";

let db: typeof import("$lib/server/db").db;
let seeds: typeof import("$lib/server/db/schema").seeds;
let adminSpoilerGet: typeof import("../../src/routes/api/admin/seed/[id]/spoiler/+server").GET;

const spoiler = {
  playthrough: {
    data: JSON.stringify({ spheres: [{ number: 0, pickups: [] }] }),
  },
  "Super Metroid - Brinstar": { "Morph Ball Room - Left Item": "Bombs" },
};

const adminEvent = (id: string) =>
  ({
    params: { id },
    locals: {
      user: { id: "admin", username: "admin", isAdmin: true },
      session: { id: "admin-session" },
    },
  }) as unknown as Parameters<typeof adminSpoilerGet>[0];

beforeAll(async () => {
  process.env.DATABASE_URL = ":memory:";
  ({ db } = await import("$lib/server/db"));
  ({ seeds } = await import("$lib/server/db/schema"));
  ({ GET: adminSpoilerGet } = await import(
    "../../src/routes/api/admin/seed/[id]/spoiler/+server"
  ));
});

afterEach(async () => {
  await db.delete(seeds);
});

describe("compressed JSON columns", () => {
  it("round-trips through the codec and decodes legacy text", () => {
    const blob = compressJson(spoiler);
    expect(isCompressedColumnValue(blob)).toBe(true);
    expect(blob.length).toBeLessThan(JSON.stringify(spoiler).length);
    expect(decodeJsonColumn(blob)).toEqual(spoiler);
    expect(decodeJsonColumnText(JSON.stringify(spoiler))).toBe(
      JSON.stringify(spoiler),
    );
    expect(decodeJsonColumn(null)).toBeNull();
  });

  it("stores new seeds compressed and reads them back as JSON", async () => {
    await db.insert(seeds).values({
      id: "compressed-seed",
      options: { Seed: 0, IncludeSpoiler: true, Configs: [{}] },
      patchData: { "0": "patch" },
      placementInfo: [],
      spoilerLog: spoiler,
      createdAt: new Date(),
    });

    const raw = await db
      .select({
        spoilerType: sql<string>`typeof(${seeds.spoilerLog})`,
        patchType: sql<string>`typeof(${seeds.patchData})`,
      })
      .from(seeds);
    expect(raw[0]).toEqual({ spoilerType: "blob", patchType: "blob" });

    const [row] = await db.select().from(seeds);
    expect(row.spoilerLog).toEqual(spoiler);
    expect(row.patchData).toEqual({ "0": "patch" });

    const response = await adminSpoilerGet(adminEvent("compressed-seed"));
    await expect(response.json()).resolves.toEqual({
      id: "compressed-seed",
      spoilerLog: spoiler,
    });
  });

  it("reads rows written before compression", async () => {
    await db.run(
      sql`INSERT INTO seed (id, options, patch_data, placement_info, spoiler_log) VALUES ('legacy-seed', '{}', '"patch"', '[]', ${JSON.stringify(spoiler)})`,
    );
    const [row] = await db.select().from(seeds);
    expect(row.spoilerLog).toEqual(spoiler);
    expect(row.patchData).toBe("patch");

    const response = await adminSpoilerGet(adminEvent("legacy-seed"));
    await expect(response.json()).resolves.toEqual({
      id: "legacy-seed",
      spoilerLog: spoiler,
    });
  });
});

describe("db-compress tool", () => {
  it("compresses legacy rows in place, skips compressed ones, and is idempotent", () => {
    const raw = new Database(":memory:");
    raw.exec(
      "CREATE TABLE seed (id TEXT PRIMARY KEY, options TEXT NOT NULL, patch_data TEXT NOT NULL, placement_info TEXT NOT NULL, spoiler_log TEXT, created_at INTEGER NOT NULL DEFAULT (current_timestamp))",
    );
    const insert = raw.prepare(
      "INSERT INTO seed (id, options, patch_data, placement_info, spoiler_log) VALUES (?, '{}', ?, '[]', ?)",
    );
    insert.run("legacy-1", '"patch-1"', JSON.stringify(spoiler));
    insert.run("legacy-2", '"patch-2"', null);
    insert.run("already", compressJson("patch-3"), compressJson(spoiler));
    insert.run("garbage", '"patch-4"', "not json");

    expect(countUncompressedSeedRows(raw)).toBe(3);
    const first = compressSeedRows(raw, { batchSize: 2 });
    expect(first.compressed).toBe(3);
    expect(first.bytesAfter).toBeLessThan(first.bytesBefore);

    const rows = raw
      .prepare(
        "SELECT id, typeof(patch_data) AS p, typeof(spoiler_log) AS s, spoiler_log, patch_data FROM seed ORDER BY id",
      )
      .all() as {
      id: string;
      p: string;
      s: string;
      spoiler_log: Buffer | string | null;
      patch_data: Buffer | string;
    }[];
    expect(rows.map((r) => [r.id, r.p, r.s])).toEqual([
      ["already", "blob", "blob"],
      ["garbage", "blob", "text"],
      ["legacy-1", "blob", "blob"],
      ["legacy-2", "blob", "null"],
    ]);
    expect(decodeJsonColumn(rows[2].spoiler_log)).toEqual(spoiler);
    expect(decodeJsonColumn(rows[2].patch_data)).toBe("patch-1");
    expect(rows[1].spoiler_log).toBe("not json");

    // Only the undecodable spoiler is left as text, and a rerun changes nothing.
    expect(countUncompressedSeedRows(raw)).toBe(1);
    expect(compressSeedRows(raw).compressed).toBe(0);
    raw.close();
  });
});
