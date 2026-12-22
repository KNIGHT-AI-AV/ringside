## ADDED Requirements

### Requirement: Keep independently valid observations

Ringside SHALL honor valid, bounded Claude and Codex windows and their observation times independently.

#### Scenario: Weekly arrives alone

- **WHEN** a newer Claude desktop sample for the same organization omits its five-hour reading
- **THEN** a retained observation keeps its age and the five-hour history ends at a qualifying five-hour omission

#### Scenario: Malformed window

- **WHEN** a malformed percentage or reset accompanies a valid sibling
- **THEN** the valid sibling remains usable and an invalid percentage cannot appear as a zero reading

#### Scenario: Documented rate limits

- **WHEN** a Claude Code status line reports five-hour or seven-day rate limits
- **THEN** the bridge records valid plan percentages, ignores unrelated budget fields and never presents an elapsed reset as current

### Requirement: Consistent visible readings

Ringside SHALL use the selected unit and fresh window, label each provider and retain readable reset details when using either clock format.

#### Scenario: Long clock detail

- **WHEN** both reset times do not fit on a single line
- **THEN** the Card keeps the alternate time together on the next line

### Requirement: Recover a missing meter

Ringside SHALL support recovery after hiding, changing displays or encountering a desktop without reliable tray support.

#### Scenario: Display removed

- **WHEN** split meters lose their display
- **THEN** both remain reachable in distinct locations

#### Scenario: Linux app menu

- **WHEN** a user opts in to a local application menu shortcut
- **THEN** Ringside can remove its managed entry without replacing an unrelated launcher

### Requirement: Isolated acceptance and packaging

Ringside SHALL keep explicit offline fixture reads within a disposable directory and reject missing or incompatible local packaging inputs.

#### Scenario: Missing data directory

- **WHEN** offline fixture mode is requested without a fully qualified data directory
- **THEN** startup exits without reading or writing the normal user profile

#### Scenario: Incomplete package

- **WHEN** an offline validation step cannot confirm the expected main application or command output
- **THEN** it reports failure rather than accepting a blank result

### Requirement: Refit visible meters and keep recovery available

Ringside SHALL keep meter controls reachable across display changes and show recovery guidance on Linux when a tray host cannot be confirmed.

#### Scenario: A monitor shrinks or its scale increases

- **WHEN** a meter anchor still fits but the right or bottom edge no longer does
- **THEN** the affected position is adjusted at the destination scale without disturbing a drag or an unaffected position

#### Scenario: Watcher without a panel

- **WHEN** the Linux tray watcher exists without a registered host, or its property is unavailable
- **THEN** hiding a meter still offers recovery guidance

### Requirement: Keep manual updates recoverable

Ringside SHALL use the exact published release tag for a matching downloadable asset and keep failed manual launches retryable.

#### Scenario: Case-sensitive tag

- **WHEN** an uploaded package has a numeric tag with a capital V, lowercase v or no prefix
- **THEN** the download and pending offer’s release notes preserve the published tag while the offer displays the version number

#### Scenario: Link opening fails

- **WHEN** the platform refuses the requested download link
- **THEN** the existing offer stays available and the user sees a retry or downloads option

### Requirement: Accessible recovery for stacked split meters

Ringside SHALL offer a persistent, focusable Combine action on interactive split meters in Sway sessions or when a Linux desktop keeps both meters at the same position. The existing user action alone changes the split preference.

#### Scenario: Sway split layout

- **WHEN** the user chooses split Card, Pill or Orb on Sway
- **THEN** either window offers Combine without hover alongside the regular controls, including at minimum scale

#### Scenario: Other Linux desktops

- **WHEN** two visible split meters remain coincident after startup
- **THEN** both offer Combine without repeated placement requests, workspace changes or an automatic join

#### Scenario: Ordinary or preview layouts

- **WHEN** a desktop has no recovery condition or the user sees a joined meter, a single provider or a preview
- **THEN** the standard layout remains unchanged
