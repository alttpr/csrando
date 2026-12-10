import { beforeAll, describe, expect, it, vi } from "vitest";
import { randomizerVersions } from "$lib/server/db/schema";
import { pickActiveVersion } from "$lib/config/version-info";
import { resolveVersionRandomizerId } from "$lib/config/normalize";
import type { Metadata } from "$lib/types";

vi.mock("$env/dynamic/private", () => ({
  env: new Proxy(
    {},
    { get: (_target, key: string) => process.env[key] ?? undefined },
  ),
}));

vi.mock("$app/environment", () => ({
  browser: false,
  dev: true,
  building: false,
  version: "test",
}));

type DbModule = typeof import("$lib/server/db");
type RandomizerModule = typeof import("$lib/server/db/randomizer");

let db: DbModule["db"];
let randomizer: RandomizerModule;

const base = {
  optionsMetadata: {},
  postGenSettings: {},
  ipsBasePatchBase64: "",
};

beforeAll(async () => {
  process.env.DATABASE_URL = ":memory:";
  ({ db } = await import("$lib/server/db"));
  randomizer = await import("$lib/server/db/randomizer");

  await db.insert(randomizerVersions).values([
    {
      ...base,
      id: "combo-old",
      randomizerId: "combo",
      versionTag: "1.0-combo",
      isActive: true,
      createdAt: new Date("2026-01-01T00:00:00Z"),
    },
    {
      ...base,
      id: "combo-new",
      randomizerId: "combo",
      versionTag: "1.1-combo",
      gitCommitHash: "abc1234",
      buildDate: new Date("2026-02-03T04:05:06Z"),
      isActive: true,
      createdAt: new Date("2026-02-01T00:00:00Z"),
    },
    {
      ...base,
      id: "combo-inactive",
      randomizerId: "combo",
      versionTag: "9.9-combo",
      isActive: false,
      createdAt: new Date("2026-03-01T00:00:00Z"),
    },
    {
      ...base,
      id: "alttpr-v",
      randomizerId: "alttpr",
      versionTag: "1.0-alttpr",
      isActive: true,
      createdAt: new Date("2026-01-15T00:00:00Z"),
    },
  ]);
});

describe("listActiveRandomizerVersions", () => {
  it("picks the newest active version per randomizer and overall", async () => {
    const versions = await randomizer.listActiveRandomizerVersions();

    expect(Object.keys(versions.byRandomizer).sort()).toEqual([
      "alttpr",
      "combo",
    ]);
    expect(versions.byRandomizer.combo).toEqual({
      id: "combo-new",
      randomizerId: "combo",
      versionTag: "1.1-combo",
      gitCommitHash: "abc1234",
      buildDate: "2026-02-03T04:05:06.000Z",
    });
    expect(versions.byRandomizer.alttpr.versionTag).toBe("1.0-alttpr");
    expect(versions.fallback?.id).toBe("combo-new");
  });

  it("agrees with the version generation would record", async () => {
    const versions = await randomizer.listActiveRandomizerVersions();
    for (const rid of ["combo", "alttpr", "unknown-game"]) {
      const generated = await randomizer.getActiveRandomizerVersionFor(rid);
      expect(pickActiveVersion(versions, rid)?.id).toBe(generated?.id);
    }
  });
});

describe("pickActiveVersion", () => {
  it("returns null without versions or for a random target", () => {
    expect(pickActiveVersion(null, "combo")).toBeNull();
    expect(
      pickActiveVersion({ byRandomizer: {}, fallback: null }, null),
    ).toBeNull();
  });
});

describe("resolveVersionRandomizerId", () => {
  const metadata = {
    settings: [{ key: "Game", type: "SingleChoice", default: "Combo" }],
  } as unknown as Metadata;

  it("lowercases the form value, else the metadata default", () => {
    expect(resolveVersionRandomizerId({ Game: "Alttpr" }, metadata)).toBe(
      "alttpr",
    );
    expect(resolveVersionRandomizerId({}, metadata)).toBe("combo");
    expect(resolveVersionRandomizerId({}, null)).toBe("alttpr");
  });

  it("is null for the random-pick target", () => {
    expect(
      resolveVersionRandomizerId({ Game: "RandomPick" }, metadata),
    ).toBeNull();
  });
});
