import { afterEach, beforeAll, beforeEach, describe, expect, it } from "vitest";

let db: typeof import("$lib/server/db").db;
let seeds: typeof import("$lib/server/db/schema").seeds;
let resolveSeedId: typeof import("$lib/server/db/seed-lookup").resolveSeedId;

const seedRow = (id: string) => ({
  id,
  options: { Seed: 0, IncludeSpoiler: true, Configs: [{}] },
  patchData: "patch",
  placementInfo: [],
  spoilerLog: null,
  createdAt: new Date(),
});

beforeAll(async () => {
  process.env.DATABASE_URL = ":memory:";
  ({ db } = await import("$lib/server/db"));
  ({ seeds } = await import("$lib/server/db/schema"));
  ({ resolveSeedId } = await import("$lib/server/db/seed-lookup"));
});

beforeEach(async () => {
  await db
    .insert(seeds)
    .values([seedRow("AbCdEf"), seedRow("TwinSeed"), seedRow("twinseed")]);
});

afterEach(async () => {
  await db.delete(seeds);
});

describe("resolveSeedId", () => {
  it("prefers the exact id", async () => {
    expect(await resolveSeedId("AbCdEf")).toEqual({
      kind: "found",
      id: "AbCdEf",
    });
    expect(await resolveSeedId("TwinSeed")).toEqual({
      kind: "found",
      id: "TwinSeed",
    });
  });

  it("accepts a case-insensitive match when it is the only one", async () => {
    expect(await resolveSeedId("abcdef")).toEqual({
      kind: "found",
      id: "AbCdEf",
    });
    expect(await resolveSeedId("ABCDEF")).toEqual({
      kind: "found",
      id: "AbCdEf",
    });
  });

  it("refuses to guess between several case-insensitive matches", async () => {
    const result = await resolveSeedId("TWINSEED");
    expect(result.kind).toBe("ambiguous");
    if (result.kind === "ambiguous") {
      expect(result.candidates.sort()).toEqual(["TwinSeed", "twinseed"]);
    }
  });

  it("reports unknown ids", async () => {
    expect(await resolveSeedId("nope")).toEqual({ kind: "not-found" });
  });
});
