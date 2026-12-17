# Design

## Context

All meter surfaces share the same observations. Controls must stay usable after the first real layout and across monitor changes. The optional provider panel has different units and consent and remains separate.

## Goals / Non-Goals

Preserve valid observations and selected settings. Keep readings local. Exclude new data sources, public deployment, signing and changes to optional-provider consent.

## Decisions

Validate each window before selection. Track age at the window level. Treat a malformed value as unavailable. The old five-hour history cannot supply reset estimates once a series ends. Retain the latest eligible fallback when the preferred window is stale.

Use the system clock by default. Make the override additive to existing preferences. Preserve provider labels and natural line wrapping.

Check reachable display geometry after layout and on display changes. Keep the Linux menu entry opt-in and distinguish user-owned launchers from managed ones. Explicit fixture mode requires a fully qualified disposable data directory.

## Risks / Trade-offs

Partial records, unknown desktop integration and mixed display scaling cannot be treated as reliable values. Use conservative fallbacks. Exercise platform-specific behavior separately from synthetic fixtures.

## Migration Plan

Existing settings continue working. The clock defaults to the system setting. Remove a managed application menu entry before reverting to an earlier build. Restore a compatible settings backup if an older version has rewritten preferences.
