#!/usr/bin/env node
// Compress the large JSON columns of existing seed rows in place.
//
//   npx tsx tools/db-compress/index.ts [--db local.db] [--batch 20] [--vacuum]
//
// New seeds are written compressed by the app; this brings rows written before
// that up to date. Safe to rerun. SQLite does not return freed pages to the
// filesystem on its own, so pass --vacuum (needs free disk space of about the
// database size while it runs) to actually shrink the file afterwards.
import Database from "better-sqlite3";
import yargs from "yargs";
import { hideBin } from "yargs/helpers";
import { compressSeedRows, countUncompressedSeedRows } from "./compress";

const argv = await yargs(hideBin(process.argv))
  .option("db", {
    type: "string",
    default: process.env.DATABASE_URL || "local.db",
    describe: "SQLite database file",
  })
  .option("batch", {
    type: "number",
    default: 20,
    describe: "Rows per transaction",
  })
  .option("vacuum", {
    type: "boolean",
    default: false,
    describe: "Run VACUUM afterwards to shrink the file",
  })
  .strict()
  .parse();

const mb = (bytes: number) => `${(bytes / 1048576).toFixed(1)} MB`;
const db = new Database(argv.db);
const fileSize = () =>
  (
    db
      .prepare(
        "SELECT page_count * page_size AS bytes FROM pragma_page_count(), pragma_page_size()",
      )
      .get() as { bytes: number }
  ).bytes;

const pending = countUncompressedSeedRows(db);
console.log(
  `${argv.db}: ${mb(fileSize())}, ${pending} seed row(s) to compress`,
);

const result = compressSeedRows(db, {
  batchSize: argv.batch,
  onBatch: (p) =>
    console.log(
      `  ${p.scanned}/${pending} rows, ${mb(p.bytesBefore)} -> ${mb(p.bytesAfter)}`,
    ),
});
console.log(
  `compressed ${result.compressed} row(s): ${mb(result.bytesBefore)} -> ${mb(result.bytesAfter)}`,
);

if (argv.vacuum) {
  console.log("vacuuming...");
  db.exec("VACUUM");
}
console.log(`${argv.db}: now ${mb(fileSize())}`);
db.close();
