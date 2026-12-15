# Ringside 2.9 · Optional provider readings

## Why

People using more than one coding tool need to see quota information without confusing a subscription limit, a count and a session token total. Existing Ringside users should keep their current two meters and settings.

## What Changes

- Add a Providers section for optional, local readings with independent units, timestamps, reset information and recovery controls.
- Accept the Antigravity CLI status line through an opt-in callback and display each quota group independently.
- Support Grok Build local billing observations where the desktop log contract is available, and manual Gemini CLI snapshots.
- Keep existing Claude and Codex meters, notifications, CLI and assistant sharing unchanged.

## Capabilities

### New Capabilities

- `optional-provider-readings` covers opt-in, projection, freshness and disconnection.

## Impact

The desktop app, local data files and status line entry point change. No cloud service, account access, network polling, provider settings writes or new paid actions are required. Real-client checks and release approval are separate.
