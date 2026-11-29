# Benchmark baselines

`ubuntu-latest.json` (recorded 2026-11-22 with job `default`, about 14 minutes) holds the BenchmarkDotNet results (merged JSON, one entry per benchmark) that the
**Benchmarks** workflow compares against. Only `ubuntu-latest` is used because timings of different
runner types are not comparable.

The 19 entries of 2026-11-22 use the precise `default` job. The 138 benchmarks added since then (features
003 to 021) were appended on 2026-11-29 from the scheduled `short` run 46260374160 (commit `2ac65d3`),
the same job the nightly comparison uses.

## Updating the baseline (deliberate, never automatic)

1. Run the **Benchmarks** workflow manually (Actions tab, choose job `default` for precise numbers).
2. Download the `benchmark-results` artifact and copy `current.json` to `benchmarks/baselines/ubuntu-latest.json`.
3. Commit it, saying why the baseline changed (new benchmark, intended speed change, new runner image).

Without a baseline file, the workflow still runs and the report says there is nothing to compare.
