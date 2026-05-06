# ChatGPT Export Splitter - Stage 1 Spec

## Purpose

Build the first ETL stage for ChatGPT export ingestion in C#.

This stage is a **raw splitter**. It reads monolithic raw export files from an input folder, validates that each file is a JSON array, streams through the array, and writes one raw conversation JSON file per array element into a split-output folder.

This stage must be **safe, restartable, and non-destructive**.

It must:
- never overwrite split output files
- never lose source files
- detect duplicate or conflicting source files using filename and content hash
- keep a manifest of what was processed
- support a regular mode and a force mode

Canonicalization is **not** part of this stage. That will be a later stage.

---

## High-level behavior

There are three folders:

- `IncomingRaw`  
  New monolithic raw input files appear here.

- `ProcessedRaw`  
  After a file is successfully split, the original raw input file is moved here.

- `SplitRaw`  
  The splitter writes one JSON file per extracted conversation record here.

There is also a manifest file, for example:

- `Manifest/splitter-manifest.json`

The splitter should process all eligible files in `IncomingRaw`.

---

## Scope

### In scope
- discovering raw input files in `IncomingRaw`
- streaming parse of each file as a JSON array
- writing one raw JSON file per array element
- computing source file hash
- conflict detection using filename and content hash
- manifest tracking
- safe completion rules
- force mode re-run for a specific file or files

### Out of scope
- canonicalizing extracted JSON
- flattening conversations
- interpreting ChatGPT schema beyond "root must be JSON array"
- validating presence of `id`, `mapping`, `title`, etc
- database loading
- downstream transforms

---

## Configuration and paths

All of `IncomingRaw`, `ProcessedRaw`, `SplitRaw`, and the manifest file path are **configurable**. Paths may be absolute or relative; when relative, they are resolved against a configurable **data root** (default: current working directory).

Example default layout under the data root:

- `IncomingRaw/`
- `ProcessedRaw/`
- `SplitRaw/`
- `Manifest/splitter-manifest.json`

Each `relativePath` stored in the manifest for a split output is **relative to `SplitRaw`** (filename only if outputs are flat under `SplitRaw`).

### Optional behavior: Case A (exact duplicate)

In **Case A** (same filename and same content hash as a completed manifest entry), the default is to **leave the file in `IncomingRaw`** and report success-with-skip.

Optional configuration: **`MoveExactDuplicateToProcessed`** (boolean). When `true`, after detecting Case A the splitter may move the duplicate source file to `ProcessedRaw` if no name collision occurs there; when `false` (default), the file stays in `IncomingRaw`.

---

## Operator interface (CLI)

The console host should support at least:

- **Verb-based invocation**: the host is a multi-step pipeline entrypoint invoked as `ChatLogImporter <verb> [options]`.
- **Current verb**: `split` for Stage 1 splitting behavior.
- **Future verbs**: additional pipeline stages (for example `normalize`) will be added under the same host.
- **Shared options**: cross-verb options should remain consistent where possible (for example `--data-root`, `--create-structure`, `--file`, and eventually other shared controls such as `--force` when relevant).
- **Paths**: data root and/or explicit paths for incoming, processed, split, and manifest (via configuration file and/or command-line overrides as implemented).
- **Data root validation**: before processing, verify expected subfolders under data root (`IncomingRaw`, `ProcessedRaw`, `SplitRaw`, and manifest parent folder). If missing, fail with a clear error unless the operator requests structure creation.
- **Data root initialization**: `--create-structure` may be used to create missing required subfolders under data root.
- **Regular run**: process all eligible files in `IncomingRaw` in the configured order.
- **File selection**: optional repeated `--file <name-or-glob>` selectors. Each selector may be a literal file name (for example `conversations.json`) or a glob pattern (for example `conversations*.json`).
- **Force mode**: `--force` plus one or more `--file <name-or-glob>` selectors. Without selectors, force mode should fail with a clear error.

When `--file` selectors are provided in regular mode, process only matched files. Without `--file`, regular mode processes all eligible files in `IncomingRaw`.

When `--force` is used, only matched selected files are subject to force cleanup and reprocessing in that run; other files in `IncomingRaw` are not forced in that run. If a literal selector does not resolve to a file, report an error.

Example:

- `ChatLogImporter split --file *.json`

---

## Hash format

- **Manifest and logs**: store SHA-256 digests as **64 lowercase hexadecimal characters** (no `0x`, no `sha256-` prefix).
- **Filename short hash** (for `hash_` identity segment): use the **first 8 hex characters** of that digest unless otherwise configured.

---

## Record index convention

- **`recordIndex`** in the manifest and the **`{recordIndex:D6}`** segment in split filenames use a **one-based** index: the first array element is `1`, displayed as `000001`, the second as `000002`, etc.

---

## Partial failure and recovery

If processing fails **after** some split files were written but **before** the manifest is updated with a **Completed** entry for that source:

- Leave the source file in `IncomingRaw`.
- **Do not** mark the source as completed in the manifest.
- **Preserve** already-written split files on disk.

On a **later regular run**, the same source is evaluated again. For each intended split output path:

- If the file **does not exist**, write it as normal.
- If it **exists** and its content hash **matches** the would-be output (per §9), treat as already present and continue (idempotent recovery).
- If it **exists** with **different** content, **fail** that source loudly without overwriting; the operator may use **force mode** to remove the prior manifest association and outputs, then re-run.

---

## Empty array

A source file whose root is a valid JSON **array with zero elements** is valid. Behavior:

- Write **no** split files.
- Append or update the manifest with a **Completed** entry with `recordCount: 0` and an empty `splitOutputs` list (after all other preconditions pass).
- Move the source to `ProcessedRaw` if §11–§12 succeed.

---

## Manifest invariant (split path ownership)

At any time after successful completion of a run, **each split output `relativePath` must appear under at most one manifest source entry** that references it in `splitOutputs`.

When loading the manifest, build an index from `relativePath` to source filename(s). If any path appears under **more than one** entry, **fail loudly** on startup or before processing (and do not delete in force mode until resolved).

---

## Rules

### 1. Input format assumptions

Assume each source file is a JSON array.

Example shape:

```json
[
  { "id": "example1", "title": "…" },
  { "id": "example2", "title": "…" }
]
```

If the root is not a JSON array:

- treat this as a validation error
- do not move the source file
- do not partially mark it as processed
- report the error clearly

Do not try to support alternate shapes in this stage.

### 2. Streaming requirement

The splitter must stream the input file rather than loading the full document into memory.

Implementation should use a streaming approach appropriate for .NET, such as:

- `Utf8JsonReader`, or another truly streaming JSON parser

Avoid materializing the full raw export file as a DOM.

It is acceptable to materialize one current array element at a time in order to write that element as an individual file.

### 3. Output philosophy

Each extracted conversation file should contain the raw array element JSON only.

Do not wrap the conversation in metadata.

Good:

```json
{
  "id": "abc",
  "title": "Example",
  "mapping": { }
}
```

Not for this stage:

```json
{
  "source_file": "conversations.json",
  "record_index": 12,
  "payload": { }
}
```

Metadata belongs in the manifest, not in the raw split files.

### 4. Naming of split files

Each split file should be named using this pattern:

`{sourceStem}_{recordIndex:D6}_{identity}.json`

Where:

- **sourceStem** — input filename without extension
- **recordIndex** — one-based index of the array element, padded to 6 digits (see **Record index convention**)
- **identity**:
  - use `id_{sanitizedConversationId}` if a usable top-level `id` string property exists
  - otherwise use `hash_{shortContentHash}` (first 8 hex chars of SHA-256 of raw JSON bytes written)

Examples:

- `conversations_000001_id_abc123.json`
- `conversations_000002_id_def456.json`
- `conversations_000003_hash_7e91c2f4.json`

#### Identity extraction

Try to read a top-level string property called `id` from the current array element.

If absent, null, empty, non-string, or unusable for filename purposes, fall back to a hash-based identity.

#### Sanitization

Conversation IDs used in filenames must be sanitized for filesystem safety.

At minimum:

- remove or replace invalid filename characters
- trim whitespace
- optionally lowercase
- optionally limit length

If sanitization makes the ID empty, fall back to hash identity.

### 5. Hashing

#### Source file hash

Compute a content hash for the entire source raw input file before processing.

Use SHA-256.

Store the full hash in the manifest (see **Hash format**).

#### Split record hash

For each extracted array element, compute a content hash for the exact raw JSON bytes written to the split file.

Use SHA-256.

Store the full hash in the manifest.

The filename may use a shortened hash, but the manifest should store the full hash.

### 6. Manifest

Use a separate manifest JSON file.

The exact schema may evolve, but it should clearly support:

- source file identity
- source processing status
- split output records
- rerun / force behavior
- diagnostics

A reasonable structure is:

```json
{
  "version": 1,
  "files": [
    {
      "sourceFileName": "conversations.json",
      "sourceFileHash": "abcdef0123456789...",
      "sourceFileSizeBytes": 123456789,
      "status": "Completed",
      "processedAtUtc": "2026-04-11T12:34:56Z",
      "recordCount": 250,
      "splitOutputs": [
        {
          "recordIndex": 1,
          "relativePath": "conversations_000001_id_abc123.json",
          "conversationId": "abc123",
          "contentHash": "abcdef0123456789..."
        }
      ]
    }
  ]
}
```

You may choose a different structure if it better supports efficient lookup, but the system must be able to answer:

- Have we seen this filename before?
- Have we seen this source content hash before?
- Have we seen this exact filename + content hash pair before?
- Which split output files were produced for this source file?
- Is this file currently completed, failed, or partially processed?
- What should be deleted in force mode?

#### Manifest persistence requirements

Manifest updates must be durable and safe.

Recommended approach:

- write a temporary manifest file
- flush it
- atomically replace the live manifest

Do not leave the manifest half-written.

### 7. Duplicate and conflict rules

There are two operating modes: **regular mode** and **force mode**.

#### Regular mode

When evaluating an incoming source file, compute:

- source filename
- source content hash

Then apply these rules:

**Case A: exact filename + exact content hash seen before**

Behavior:

- report that this exact file has already been processed
- do not treat this as an error
- do not produce new output
- default: leave the source file in `IncomingRaw` and report it (see **Optional behavior: Case A** for `MoveExactDuplicateToProcessed`)

**Case B: filename seen before, but with a different content hash**

Behavior:

- treat as an error / conflict
- do not process
- do not move the source file
- report clearly that the filename was reused with different content

**Case C: content hash seen before, but under a different filename**

Behavior:

- treat as an error / conflict
- do not process
- do not move the source file
- report clearly that duplicate content was supplied under a different filename

**Case D: neither filename nor content hash seen before**

Behavior:

- process normally

This stage should be conservative. Suspicious duplication should complain rather than guess.

### 8. Force mode

Force mode allows rerunning a source file even when it has already been processed or conflicts with prior progress.

#### Force mode intent

If the operator explicitly says force, the splitter may erase prior progress related to that source file and run again.

#### Force mode behavior

Given a selected source file in `IncomingRaw`:

- compute its current filename and content hash
- find matching or conflicting manifest entries by filename and/or content hash
- emit a warning describing what prior progress will be removed
- delete the split output files associated with the manifest entry or entries being replaced
- remove or replace the corresponding manifest entry or entries
- re-run processing from scratch for the current source file

#### Safety requirements in force mode

- only delete split output files that are explicitly associated with the source file entry being forced
- if an expected old split output file is missing, report it but continue cautiously
- if a split output path is associated with multiple source entries, fail loudly rather than deleting ambiguously
- force mode should still never overwrite an existing unrelated file silently

### 9. Output collision rules

The splitter must never overwrite an existing split output file.

When about to write a split output file:

- If the target path does not exist — write it normally.
- If the target path already exists — compare the existing file content hash with the would-be output content hash.

If identical:

- treat as already present
- do not rewrite
- this may happen during recovery scenarios (see **Partial failure and recovery**)

If different:

- fail loudly
- do not overwrite
- mark the source file processing as failed
- do not move the source file to `ProcessedRaw`

### 10. Processing order

Process eligible source files in **lexicographic order by file name** (ordinal, case-sensitive or case-insensitive per OS default for the directory API used).

For each eligible source file in `IncomingRaw`:

- inspect source file metadata (size, etc. as needed)
- compute source file hash
- consult manifest
- resolve duplicate/conflict policy
- begin processing
- stream-read the array
- for each record:
  - extract raw JSON for that record
  - determine identity
  - determine output path
  - compute split record hash
  - write split file safely
  - collect manifest entry data
- once all records are successfully written:
  - update manifest durably
  - move source file to `ProcessedRaw`
  - report success

If any failure occurs before completion:

- do not move the source file
- preserve already-written split files unless cleanup is explicitly implemented for that failure path
- record failure details in logs
- do not mark the source file as completed

### 11. Safe write rules

#### Split output write

For each split output file:

- write to a temporary file in the same directory if practical
- flush
- atomically rename to final path

This reduces risk of partial files.

#### Manifest write

- write temporary manifest
- flush
- atomically replace existing manifest

#### Source file move

Only move the source file to `ProcessedRaw` after:

- all split outputs were successfully written
- manifest update succeeded

If move fails:

- report failure clearly
- do not delete the source file
- do not try to compensate by deleting all outputs automatically

### 12. Source file move rules

When a source file is successfully completed, move it from `IncomingRaw` to `ProcessedRaw` using its original filename.

If a file with that same name already exists in `ProcessedRaw`:

- fail loudly
- do not silently rename
- leave the source file in `IncomingRaw`
- keep manifest and outputs consistent with **§11**: the manifest should already have been updated with the completed entry before the move is attempted; if the move fails, the manifest reflects completion while the source remains in `IncomingRaw` — report this clearly for operator follow-up

This is intentionally conservative.

### 13. Failure behavior

The splitter must prefer safety over convenience.

#### General principle

- Never lose the source file.
- Never overwrite existing output.
- Never silently reinterpret conflicts.

#### Examples of failure cases

- source file is not valid JSON
- root is not a JSON array
- source filename conflict
- source content hash conflict
- target split output file exists with different content
- processed destination filename already exists
- manifest cannot be written
- source move fails
- stream parsing fails mid-file

#### On failure

- emit clear diagnostics
- leave the source file in `IncomingRaw` (unless a later successful move completes)
- do not mark as completed
- preserve enough evidence for a later recovery or force run

### 14. Logging and operator messages

Operator-facing messages should be explicit.

Examples:

- **Exact duplicate already processed**  
  `File 'conversations.json' with hash 'abc123...' has already been processed. No action taken.`

- **Filename reused with different content**  
  `Conflict: filename 'conversations.json' has been seen before with a different content hash.`

- **Same content seen under different filename**  
  `Conflict: content hash 'abc123...' has already been processed under filename 'chat-export-2026-04-10.json'.`

- **Force warning**  
  `Force mode enabled. Removing prior manifest entry and 250 associated split files for source 'conversations.json' before reprocessing.`

- **Validation error**  
  `Validation error: root JSON token is Object, but this stage requires Array.`

### 15. Implementation notes for streaming

Because the file may be large, use a streaming parser that can iterate the root array without loading the full document.

One acceptable pattern is:

- stream tokens from the root array
- when an array element begins, copy that element into a buffer or temporary structure
- serialize that single element to output

The important part is:

- do not parse the whole source export into memory as a `JsonDocument` or `JArray`

### 16. Acceptance criteria

The stage is complete when all of the following are true:

- It reads raw files from `IncomingRaw`.
- It rejects non-array JSON root structures.
- It processes the file as a stream.
- It writes one raw JSON file per array element into `SplitRaw`.
- It never overwrites an existing split file.
- It computes and stores source file hash and split record hashes.
- It maintains a durable manifest.

In regular mode:

- exact filename + exact content hash already seen => report and skip
- same filename with different content => error
- same content with different filename => error

In force mode:

- prior progress for the targeted source file can be removed and rebuilt

It only moves the source file to `ProcessedRaw` after successful completion.

If any step fails, the source file is not lost.

### 17. Test scenarios

Implement tests for at least these cases:

**Happy path**

- valid JSON array
- multiple records
- records with `id`
- records without `id`

**Validation**

- invalid JSON
- root object instead of root array
- empty array

**Duplicate handling**

- exact same filename and content hash already processed
- same filename, different content
- same content, different filename

**Output collisions**

- target split file already exists with identical content
- target split file already exists with different content

**Force mode**

- force rerun removes prior manifest entry and associated outputs
- force rerun rebuilds successfully

**Safety**

- manifest write failure
- move to processed folder failure
- partial split output failure mid-run

### 18. Design intent summary

This stage should act like a cautious ingestion gate.

It is not trying to understand ChatGPT deeply yet. It is trying to do four things well:

- safely accept new raw exports
- reject suspicious duplicates and conflicts
- split raw array elements into stable individual files
- preserve provenance and recoverability

Keep the implementation conservative, explicit, and restart-friendly.
