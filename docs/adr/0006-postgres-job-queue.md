# 0006: Postgres-backed job queue for ingestion (SQS later)

**Status:** Accepted, November 2026

## Context

Upload ran extraction and embedding inside the HTTP request, with all chunks in one embedding call,
which fails for large PDFs and ties up the request.

## Decision

Asynchronous ingestion with the job table as the queue: `POST /api/documents/upload-async` stores an
`IngestionJob` (with the file) and returns 202; a `BackgroundService` claims jobs with
`UPDATE ... WHERE id = (SELECT ... FOR UPDATE SKIP LOCKED LIMIT 1)`, processes them as the job's tenant,
embeds in batches of 32 and retries up to 3 times with exponential backoff and jitter. Jobs stuck in
`Processing` (a crashed worker) are reclaimed after 10 minutes.

## Consequences

- No new infrastructure: works the same in Docker Compose and Azure; queued work survives restarts;
  several API instances never take the same job (integration test: 8 concurrent claims, 1 winner).
- Files are stored in Postgres (`bytea`) until processed; fine for policy PDFs, not for large volumes.
- The AWS Terraform provisions S3 and an SQS queue with a dead-letter queue. Moving to them (file in
  S3, message in SQS, same worker logic) is the next step when volume or multi-region needs it.
