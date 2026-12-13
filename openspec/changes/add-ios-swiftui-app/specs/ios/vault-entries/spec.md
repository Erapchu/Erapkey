# Spec Delta

## Purpose

Defines what the owner can do with vault entries on an iPhone: browse, search, sort and group, view and copy fields, see TOTP codes, edit all four entry types, and use the trash. Results match the Windows app.

## ADDED Requirements

### Requirement: Entry list with search
The app SHALL list all non-trashed entries of the vault (logins, cards, hosts, SSH keys) and filter them as the owner types. It SHALL use the same matching as the Windows app: title, website, username, and masked card number.

#### Scenario: Search by website
- **WHEN** the owner types "github" in the search field
- **THEN** entries whose title or website contains "github" are shown and others are hidden

### Requirement: Sort and group like the desktop
The app SHALL offer the sort types and orders the Windows app offers, and SHALL show entries under their groups. The chosen sort MUST persist across launches.

#### Scenario: Sort persists
- **WHEN** the owner chooses a sort order and restarts the app
- **THEN** the list uses the chosen sort order

#### Scenario: Entries in groups
- **WHEN** entries are assigned to groups in the vault
- **THEN** the list shows them under those groups, and ungrouped entries separately

### Requirement: Entry details by type
The app SHALL show the fields of each entry type. Login: website, username, password, TOTP, notes, extra fields. Card: number, holder, expiry, CVV, PIN, brand. Host: hostname, port, username, linked SSH key. SSH key: public key, private key, passphrase. Secret fields MUST be hidden until the owner reveals them.

#### Scenario: Reveal a password
- **WHEN** the owner opens a login and taps reveal on the password
- **THEN** the password is shown, and it is hidden again when the owner leaves the entry

#### Scenario: Expired card
- **WHEN** the owner opens a card whose expiry date has passed
- **THEN** the card is marked as expired

### Requirement: Copy fields to a local, expiring clipboard
The app SHALL copy any field to the clipboard on request. Secret fields MUST be marked local-only, so they are not shared with other devices through Universal Clipboard, and MUST expire after 30 seconds, matching the Windows clear delay.

#### Scenario: Copy a password
- **WHEN** the owner copies a password
- **THEN** the app confirms the copy, the password can be pasted in another app, and after 30 seconds it is no longer on the clipboard

### Requirement: Live TOTP codes
For logins with a TOTP configuration, the app SHALL show the current code and the time left. It SHALL refresh the code when the period ends, and SHALL copy the code on request.

#### Scenario: Code rolls over
- **WHEN** the owner watches a TOTP code until its period ends
- **THEN** the next code replaces it without reopening the entry

### Requirement: Add TOTP by scanning or pasting
The app SHALL add a TOTP configuration to a login from a QR code scanned with the camera, from a QR image picked from Photos, or from a pasted otpauth link or secret.

#### Scenario: Scan a QR code
- **WHEN** the owner scans an otpauth QR code while editing a login
- **THEN** the login gets that TOTP configuration and shows a code after saving

#### Scenario: Not a TOTP QR code
- **WHEN** the scanned QR code is not an otpauth link
- **THEN** the app says so and the login is unchanged

### Requirement: Create, edit and delete entries
The app SHALL create and edit entries of all four types and SHALL move deleted entries to the trash. Saving MUST keep vault data the iPhone app does not show or edit unchanged.

#### Scenario: Edit a password
- **WHEN** the owner changes the password of a login and saves
- **THEN** the new password is stored, the old one is added to the password history, and the entry's modification time is updated

#### Scenario: Card number validation
- **WHEN** the owner enters a card number that fails the checksum
- **THEN** the app warns that the number looks wrong but still allows saving

#### Scenario: Generate an SSH key
- **WHEN** the owner creates an SSH key entry and asks to generate a key
- **THEN** a new Ed25519 key pair is stored and its public key can be copied

#### Scenario: Data from a newer desktop is kept
- **WHEN** an entry contains data the iPhone app does not display and the owner edits and saves the entry
- **THEN** that data is still present in the vault afterwards

### Requirement: Password history
The app SHALL show the password history of a login with the date of each change. Each past password MUST be revealable and copyable.

#### Scenario: View history
- **WHEN** the owner opens the history of a login whose password changed twice
- **THEN** two past passwords are listed, newest first, with their change dates

### Requirement: Groups
The app SHALL create, rename and delete groups and move entries between groups. Deleting a group MUST NOT delete its entries.

#### Scenario: Delete a group
- **WHEN** the owner deletes a group that holds entries
- **THEN** the group is removed and its entries become ungrouped

### Requirement: Trash
The app SHALL list trashed entries, restore them, and delete them permanently after confirmation. Entries SHALL be purged after the same retention period the Windows app uses.

#### Scenario: Restore from trash
- **WHEN** the owner restores an entry from the trash
- **THEN** the entry returns to the list in its previous group, if that group still exists

#### Scenario: Delete permanently
- **WHEN** the owner deletes a trashed entry permanently and confirms
- **THEN** the entry is removed from the vault, and the removal reaches other devices on the next sync
