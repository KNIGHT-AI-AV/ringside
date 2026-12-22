## ADDED Requirements

### Requirement: GitHub Copilot quota by consent

Ringside SHALL accept an account quota snapshot only through a bounded local callback for the active opt-in generation.

#### Scenario: Disconnect during input

- **WHEN** a user disconnects and re-enables while an older callback is waiting
- **THEN** the older callback cannot add readings to the new connection

#### Scenario: Sensitive or unknown fields

- **WHEN** the input includes account details or unrecognized quota types
- **THEN** no raw input, unknown labels or account fields are saved or shown

### Requirement: Account quota display

Ringside SHALL keep finite and unlimited Copilot entitlements distinct, withhold expired values and exclude account readings from the core meters and assistant output.

#### Scenario: Mixed snapshot

- **WHEN** a snapshot contains a valid percentage and a separate unlimited entitlement
- **THEN** only the percentage draws a bar and the unlimited row is labeled as unlimited

#### Scenario: Invalid or absent group

- **WHEN** a newer valid snapshot omits a group or supplies an invalid value
- **THEN** its old amount is no longer shown and other valid groups remain independent

#### Scenario: Repeated input

- **WHEN** identical readings arrive for an hour
- **THEN** their original age remains visible and the amounts expire

### Requirement: Preserve quota units and timing

Ringside SHALL keep source-specific observation and reset semantics when reading optional quotas.

#### Scenario: Gemini CLI reports a rounded percentage

- **WHEN** a user enters a whole CLI used percentage below 100 or Limit reached
- **THEN** the snapshot stores the corresponding percent left, while a bare number remains percent left and ambiguous 100% used is rejected

#### Scenario: Absolute reset is unusable

- **WHEN** Antigravity supplies an invalid absolute reset and a valid relative countdown
- **THEN** the relative deadline still expires the reading

#### Scenario: Ambiguous consent boundary

- **WHEN** a Grok event has exactly the consent timestamp
- **THEN** it remains excluded until the provider records a newer event
