import zlib from "node:zlib";
import { customType } from "drizzle-orm/sqlite-core";

// Compressed columns hold the brotli stream of the JSON text as a BLOB; rows written
// before compression still hold plain JSON text, and both decode transparently
// (SQLite keeps a BLOB as-is in a TEXT-affinity column, so no schema change).

const BROTLI_QUALITY = 5;

export function compressJsonText(text: string): Buffer {
  return zlib.brotliCompressSync(Buffer.from(text, "utf8"), {
    params: {
      [zlib.constants.BROTLI_PARAM_QUALITY]: BROTLI_QUALITY,
      [zlib.constants.BROTLI_PARAM_SIZE_HINT]: text.length,
    },
  });
}

export function compressJson(value: unknown): Buffer {
  return compressJsonText(JSON.stringify(value));
}

/** The stored document as JSON text, whether the row is compressed or legacy text. */
export function decodeJsonColumnText(
  raw: Buffer | Uint8Array | string | null | undefined,
): string | null {
  if (raw == null) return null;
  if (typeof raw === "string") return raw;
  return zlib.brotliDecompressSync(raw).toString("utf8");
}

export function decodeJsonColumn(
  raw: Buffer | Uint8Array | string | null | undefined,
): unknown {
  const text = decodeJsonColumnText(raw);
  return text === null ? null : JSON.parse(text);
}

/** Whether a raw driver value is already stored compressed. */
export function isCompressedColumnValue(raw: unknown): boolean {
  // Cross-realm safe (a Buffer from node:zlib is not `instanceof` a jsdom realm's Uint8Array).
  return ArrayBuffer.isView(raw);
}

/**
 * Drizzle column type: JSON in application code, brotli BLOB in the database.
 * Declared with TEXT affinity so it replaces a `text(..., { mode: "json" })`
 * column without a migration.
 */
export const compressedJson = customType<{
  data: unknown;
  driverData: Buffer | string;
}>({
  dataType() {
    return "text";
  },
  toDriver(value: unknown): Buffer {
    return compressJson(value);
  },
  fromDriver(value: Buffer | string): unknown {
    return decodeJsonColumn(value);
  },
});
