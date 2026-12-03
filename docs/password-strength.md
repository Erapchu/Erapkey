# Password strength indicator

The local zxcvbn estimate appears while editing a login password, creating a new vault or changing its master password. It does not evaluate the current password or an unlock attempt. No passwords are sent to a service, and the score is advisory: saving, vault encryption and password requirements are unchanged.

The score is an estimate based on length and recognizable patterns, not a check against breaches. Dictionary coverage is best for English, with a small supplement for common Russian choices. Inputs longer than 128 UTF-16 code units are not scored; they are not truncated by the indicator.

## Windows smoke test

Use an isolated test vault. In the login editor, paste a weak password and a random one, then clear the field and verify that the meter disappears. Create a test vault, change its master password and lock/reopen the vault with the new password. Verify that only the new-password fields show a meter, including when using the reveal toggle on first run. Switch between English and Russian; verify the text and check that all controls fit at your usual display scale.
