import type Database from "better-sqlite3";
import {
  compressJsonText,
  isCompressedColumnValue,
} from "../../src/lib/server/db/compression";

export const COMPRESSED_SEED_COLUMNS = ["spoiler_log", "patch_data"] as const;

export interface CompressProgress {
  scanned: number;
  compressed: number;
  bytesBefore: number;
  bytesAfter: number;
}

/**
 * Compress the JSON columns of seed rows that still hold plain text (rows
 * written before compressed columns existed). Idempotent: rows already
 * holding a BLOB are left alone, so it is safe to rerun or to stop midway.
 * Rows are rewritten in batches, each in its own transaction, so a long run
 * never holds the database locked for more than one batch.
 */
export function compressSeedRows(
  db: Database.Database,
  options: { batchSize?: number; onBatch?: (p: CompressProgress) => void } = {},
): CompressProgress {
  const batchSize = Math.max(1, options.batchSize ?? 20);
  const columnList = COMPRESSED_SEED_COLUMNS.join(", ");
  const textRowFilter = COMPRESSED_SEED_COLUMNS.map(
    (c) => `typeof(${c}) = 'text'`,
  ).join(" OR ");

  const ids = db
    .prepare(`SELECT id FROM seed WHERE ${textRowFilter} ORDER BY created_at`)
    .all() as { id: string }[];
  const read = db.prepare(`SELECT ${columnList} FROM seed WHERE id = ?`);
  const write = db.prepare(
    `UPDATE seed SET ${COMPRESSED_SEED_COLUMNS.map((c) => `${c} = ?`).join(", ")} WHERE id = ?`,
  );

  const progress: CompressProgress = {
    scanned: 0,
    compressed: 0,
    bytesBefore: 0,
    bytesAfter: 0,
  };

  const runBatch = db.transaction((batch: { id: string }[]) => {
    for (const { id } of batch) {
      const row = read.get(id) as Record<string, unknown> | undefined;
      progress.scanned++;
      if (!row) continue;
      let changed = false;
      const values = COMPRESSED_SEED_COLUMNS.map((column) => {
        const raw = row[column];
        if (typeof raw !== "string") return raw; // NULL or already compressed
        // A non-JSON legacy value would fail on read too; keep it untouched
        // rather than encode something the app cannot decode.
        try {
          JSON.parse(raw);
        } catch {
          return raw;
        }
        const compressed = compressJsonText(raw);
        progress.bytesBefore += Buffer.byteLength(raw, "utf8");
        progress.bytesAfter += compressed.length;
        changed = true;
        return compressed;
      });
      if (!changed) continue;
      write.run(...values, id);
      progress.compressed++;
    }
  });

  for (let i = 0; i < ids.length; i += batchSize) {
    runBatch(ids.slice(i, i + batchSize));
    options.onBatch?.(progress);
  }
  return progress;
}

/** Whether any seed row still holds an uncompressed JSON column. */
export function countUncompressedSeedRows(db: Database.Database): number {
  const filter = COMPRESSED_SEED_COLUMNS.map(
    (c) => `typeof(${c}) = 'text'`,
  ).join(" OR ");
  const row = db
    .prepare(`SELECT count(*) AS n FROM seed WHERE ${filter}`)
    .get() as { n: number };
  return row.n;
}

export { isCompressedColumnValue };
