# Design

## Context

The dashboard chooses between two fixed providers and assumes percentages. A count has no denominator, and a model group does not establish a quota for the whole account.

## Goals / Non-Goals

Offer a separate local view with explicit consent, original units and an observation age. Keep the existing meters and assistant contracts stable. Exclude provider credentials, APIs, inferred plan limits and automatic configuration.

## Decisions

- Project optional data into independent quota rows. Only fresh, valid rows show an amount. Keep the existing one-hour upper bound on freshness and stop showing a value at its reset.
- Process Antigravity CLI callbacks before single-instance activation. Save a bounded, per-user quota projection atomically and preserve each unchanged group's observation time.
- Read Grok Build only while enabled, from a bounded local log tail. Require a new billing observation after an account change. Do not store raw records.
- Label Gemini CLI snapshots as manual. Allow correction, replacement and removal.

## Risks / Trade-offs

A callback may repeat old figures. Treat age as time since local observation and avoid renewing it on countdown ticks. Client formats may change. Prefer unavailable over an inferred value. A local feed cannot distinguish concurrent accounts. Support one active profile per source.

## Migration Plan

The feature is off by default. There is no settings migration. Disconnect the optional feeds, remove the CLI hook and delete any manual snapshot before rolling back to a build without the Providers section.
