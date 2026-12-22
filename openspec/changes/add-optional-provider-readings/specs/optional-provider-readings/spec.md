## ADDED Requirements

### Requirement: Keep optional readings distinct

Ringside SHALL show optional readings separately from Claude and Codex with source, age, units and an explicit unavailable, disabled, stale or reset state where applicable.

#### Scenario: Count-only quota

- **WHEN** a model group reports a remaining count without a denominator
- **THEN** the view shows the count and never converts it into a percentage

#### Scenario: An observation expires

- **WHEN** a reset has passed or an observation is at least one hour old
- **THEN** the current value is withheld and the reason is shown

#### Scenario: Stale quick panel reading

- **WHEN** a pinned reading is stale
- **THEN** the panel shows its observation age without requiring hover and omits the meter bar

### Requirement: Antigravity CLI consent and privacy

Ringside SHALL require explicit local consent before accepting bounded Antigravity CLI quota input and SHALL discard unrelated session content.

#### Scenario: Status changes without a new reading

- **WHEN** an unchanged quota is repeated while its countdown advances
- **THEN** the original observation time and reset remain fixed

#### Scenario: Disconnect

- **WHEN** a user disconnects the local feed
- **THEN** Ringside removes the quota details and ignores subsequent callbacks until enabled again

### Requirement: Grok Build observations

Ringside SHALL use a supported coding-credit percentage from a fresh, opted-in local observation and SHALL avoid extrapolating from other billing fields.

#### Scenario: New request failed

- **WHEN** a newer relevant log event reports an error or omits the percentage
- **THEN** the earlier credit percentage is withheld

### Requirement: Manual Gemini CLI snapshots

Ringside SHALL identify a manually entered remaining quota as manual and allow it to be replaced or removed.

#### Scenario: Invalid input

- **WHEN** a user enters a percentage outside the inclusive zero-to-one-hundred range
- **THEN** Ringside explains the valid range and leaves the prior snapshot intact

### Requirement: Quick access

Ringside SHALL open Providers from the widget controls and tray. Showing optional readings directly in the widget controls SHALL require a separate opt-in.

#### Scenario: Quick panel enabled

- **WHEN** a person enables this view and opens the controls
- **THEN** each active group shows its own amount or availability status, with a filled bar only for a fresh percentage
