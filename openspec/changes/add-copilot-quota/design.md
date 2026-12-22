## Decisions

Use the SDK account quota map on standard input. Ringside does not install an SDK, read account data, authenticate, start a process or request a refresh. The producer is separate and must run only when its owner intends to submit an observation. The app and command shim both support the callback.

An atomic local file holds a connection generation and up to three allowlisted rows. A callback must capture the generation before waiting for input and check it again under a per-user lock. No raw JSON, account identifiers or arbitrary group names are persisted. Disconnect deletes the file. Repeated equal rows retain their age. The shared one-hour limit applies to unlimited readings too.

## Risks

A callback carries no identity. Use one account per connection. Unknown quota groups have no UI until their meaning is documented. A missing or invalid reading cannot infer plan availability.
