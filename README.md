# ChatExplorer

ChatExplorer is a multi-phase project for turning raw ChatGPT export data into a searchable local knowledge system.

The current focus is building command-line ingestion tools that process exported chat logs safely and incrementally, then prepare them for richer search experiences.

## Project Direction

The ingestion pipeline is planned in phases:

1. **Split raw exports** into stable per-conversation files.
2. **Import structured data into SQLite** for reliable querying and provenance.
3. **Generate embeddings** for semantic search.
4. **Build vector indexes** to support fast similarity retrieval.
5. **Expose a web/API front end** for exploration, search, and scoring experiments.

## Why this exists

Raw ChatGPT exports are useful, but hard to search deeply at scale. This project aims to make those logs easier to work with by combining:

- safe ETL-style ingestion,
- reproducible local storage,
- semantic retrieval,
- and an experimentation surface for improving relevance and ranking.

## Current status

Stage 1 (splitter) is in active development. It provides a conservative first ingestion gate that prepares raw exports for downstream phases without destructive behavior.

## Repository layout

- `src/` - CLI app(s), pipeline logic, and tests
- `docs/` - stage specs and design notes
- `data/` - local working data folders for pipeline runs

## Near-term goals

- complete Stage 1 hardening and test coverage,
- implement SQLite import stage,
- add embedding + vector indexing workflow,
- start a web/API layer for interactive search and scoring experiments.
