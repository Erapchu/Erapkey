import XCTest

/// UI flows against real Erapkey Core in the simulator. Every launch starts from an empty data folder; fixture
/// launches get the synthetic vault created through Core (Debug builds with a fixture bridge only, docs/ios.md).
/// Screenshots are attached with `keepAlways` and extracted into the CI artifact by Build-iOS.sh.
final class ErapkeyUITests: XCTestCase {
    private static let fixturePassword = "fixture-master-password"
    private static let slow: TimeInterval = 90

    override func setUp() {
        continueAfterFailure = false
    }

    // MARK: - Start and first run

    func testFirstRunScreenAppears() {
        let app = launch()

        XCTAssertTrue(app.buttons["createVault"].waitForExistence(timeout: Self.slow))
        XCTAssertTrue(app.buttons["chooseVaultFile"].exists)
        snap("FirstRun")
    }

    func testCreateVaultOpensAnEmptyVaultAndLocks() {
        let app = launch()
        type(into: app.secureTextFields["newPassword"], "a new master password")
        type(into: app.secureTextFields["confirmPassword"], "a new master password")
        app.buttons["createVault"].tap()

        XCTAssertTrue(app.staticTexts["No entries yet"].waitForExistence(timeout: Self.slow))
        snap("EmptyVault")

        app.buttons["lock"].tap()
        XCTAssertTrue(app.secureTextFields["password"].waitForExistence(timeout: 10))
    }

    // MARK: - Unlock

    func testWrongPasswordKeepsTheVaultLockedAndClearsTheField() {
        let app = launch(fixture: true)
        unlock(app, password: "not the password")

        XCTAssertTrue(app.staticTexts["unlockError"].waitForExistence(timeout: Self.slow))
        let value = app.secureTextFields["password"].value as? String ?? ""
        XCTAssertFalse(value.contains("•"), "The password field keeps the wrong password")
        snap("UnlockWrongPassword")
    }

    // MARK: - Browsing

    func testBrowseEveryEntryType() {
        let app = launch(fixture: true)
        XCTAssertTrue(app.secureTextFields["password"].waitForExistence(timeout: Self.slow))
        snap("Unlock")
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
        snap("Vault")

        open(app, "GitHub")
        let password = app.staticTexts["password-value"]
        XCTAssertTrue(password.waitForExistence(timeout: 30))
        XCTAssertNotEqual(password.label, "current-example-password", "A secret is shown before it is asked for")
        app.buttons["password-reveal"].tap()
        XCTAssertTrue(waitFor(password, label: "current-example-password"))
        XCTAssertTrue(app.staticTexts["totp-value"].exists)
        snap("Login")
        back(app)

        open(app, "Old card")
        XCTAssertTrue(app.staticTexts["expired"].waitForExistence(timeout: 30))
        snap("CardExpired")
        back(app)

        open(app, "Build server")
        XCTAssertTrue(element(app, containing: "build.example").waitForExistence(timeout: 30))
        snap("Host")
        back(app)

        open(app, "Build key")
        XCTAssertTrue(app.staticTexts["privateKey-value"].waitForExistence(timeout: 30))
        snap("SshKey")
    }

    func testSearchFindsByWebsite() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))

        search(app, "mail.example")

        XCTAssertTrue(entry(app, "Mail").waitForExistence(timeout: 10))
        XCTAssertFalse(entry(app, "GitHub").exists)
        snap("Search")
    }

    func testDarkAppearance() {
        let app = launch(fixture: true, appearance: "dark")
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
        snap("VaultDark")

        open(app, "Travel card")
        XCTAssertTrue(app.staticTexts["cardNumber-value"].waitForExistence(timeout: 30))
        snap("CardDark")
        back(app)

        open(app, "GitHub")
        XCTAssertTrue(app.staticTexts["totp-value"].waitForExistence(timeout: 30))
        snap("LoginDark")
        back(app)

        open(app, "Build server")
        XCTAssertTrue(element(app, containing: "build.example").waitForExistence(timeout: 30))
        snap("HostDark")
        back(app)

        open(app, "Build key")
        XCTAssertTrue(app.staticTexts["privateKey-value"].waitForExistence(timeout: 30))
        snap("SshKeyDark")
    }

    // MARK: - Import

    func testImportKeepsTheVaultOnlyWithTheRightPassword() {
        let app = launch(fixture: true, importFixture: true)
        XCTAssertTrue(element(app, containing: "Fixture vault.dat").waitForExistence(timeout: Self.slow))

        type(into: app.secureTextFields["importPassword"], "not the password")
        app.buttons["confirmImport"].tap()
        XCTAssertTrue(app.staticTexts["firstRunError"].waitForExistence(timeout: Self.slow))
        snap("ImportWrongPassword")

        type(into: app.secureTextFields["importPassword"], Self.fixturePassword)
        app.buttons["confirmImport"].tap()
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
    }

    // MARK: - Settings that last

    func testSortChoiceSurvivesARelaunch() {
        var app = launch(fixture: true)
        unlock(app)
        // Rows near the end may be off screen; GitHub and Mail are visible in both orders.
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
        XCTAssertLessThan(entry(app, "GitHub").frame.minY, entry(app, "Mail").frame.minY)

        app.buttons["sortMenu"].tap()
        let descending = app.descendants(matching: .any)["Descending"].firstMatch
        XCTAssertTrue(descending.waitForExistence(timeout: 10))
        descending.tap()
        XCTAssertTrue(waitUntil { self.entry(app, "Mail").frame.minY < self.entry(app, "GitHub").frame.minY })
        snap("SortDescending")

        app.terminate()
        app = launch(fixture: true, reset: false)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
        XCTAssertLessThan(entry(app, "Mail").frame.minY, entry(app, "GitHub").frame.minY)
    }

    // MARK: - Copying and codes

    func testCopiedValueCanBePastedInTheApp() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
        open(app, "GitHub")

        let username = element(app, containing: "owner@example.test")
        XCTAssertTrue(username.waitForExistence(timeout: 30))
        username.tap()
        XCTAssertTrue(app.descendants(matching: .any)["toast"].waitForExistence(timeout: 5))
        snap("Copied")
        back(app)

        let field = app.searchFields.firstMatch
        field.tap()
        let clear = field.buttons["Clear text"]
        if clear.exists {
            clear.tap()
        }
        field.press(forDuration: 1.2)
        let paste = app.menuItems["Paste"].exists ? app.menuItems["Paste"] : app.buttons["Paste"]
        XCTAssertTrue(paste.waitForExistence(timeout: 10), "No Paste command")
        paste.tap()
        XCTAssertTrue(waitUntil { (field.value as? String) == "owner@example.test" })
    }

    func testOneTimeCodeChangesWithThePeriod() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
        open(app, "GitHub")

        let code = app.staticTexts["totp-value"]
        XCTAssertTrue(waitUntil(timeout: 30) { code.exists && code.label.allSatisfy { $0.isNumber || $0 == " " } })
        let first = code.label
        XCTAssertTrue(waitUntil(timeout: 40) { code.label != first }, "The code did not change after a period")
    }

    // MARK: - Locking

    func testLeavingTheAppLocksTheVault() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))

        XCUIDevice.shared.press(.home)
        sleep(2)
        app.activate()

        XCTAssertTrue(app.secureTextFields["password"].waitForExistence(timeout: 15))
    }

    func testIdleVaultLocks() {
        let app = launch(fixture: true, environment: ["ERAPKEY_IDLE_SECONDS": "4"])
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))

        XCTAssertTrue(app.secureTextFields["password"].waitForExistence(timeout: 20))
        snap("IdleLocked")
    }

    // MARK: - Editing

    func testCreateEachType() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))

        addEntry(app, .login)
        type(into: app.textFields["edit-title"], "Bank")
        type(into: app.textFields["edit-username"], "me@bank.example")
        type(into: app.secureTextFields["edit-password"], "bank-password-1")
        type(into: app.textFields["edit-website"], "bank.example")
        snap("EditLogin")
        app.buttons["save"].tap()
        XCTAssertTrue(element(app, containing: "me@bank.example").waitForExistence(timeout: Self.slow))
        XCTAssertTrue(app.staticTexts["password-value"].exists)
        snap("NewLogin")
        back(app)

        addEntry(app, .card)
        type(into: app.textFields["edit-title"], "Spare card")
        let number = app.textFields["edit-number"]
        typeKeys(into: number, "4111111111111112")
        expectValue(of: number, "4111 1111 1111 1112")
        XCTAssertTrue(app.descendants(matching: .any)["checksumWarning"].waitForExistence(timeout: 10),
                      "No checksum warning for \(number.value as? String ?? "nil")")
        snap("EditCardChecksum")
        number.typeText(XCUIKeyboardKey.delete.rawValue)
        number.typeText("1")
        expectValue(of: number, "4111 1111 1111 1111")
        XCTAssertTrue(waitUntil { !app.descendants(matching: .any)["checksumWarning"].exists })
        let expiry = app.textFields["edit-expiry"]
        typeKeys(into: expiry, "1230")
        expectValue(of: expiry, "12/30")
        type(into: app.secureTextFields["edit-cvv"], "321")
        app.buttons["save"].tap()
        XCTAssertTrue(element(app, containing: "1111").waitForExistence(timeout: Self.slow))
        XCTAssertTrue(element(app, containing: "Visa").exists)
        snap("NewCard")
        back(app)

        addEntry(app, .sshKey)
        type(into: app.textFields["edit-title"], "Phone key")
        app.buttons["generateKey"].tap()
        XCTAssertTrue(app.descendants(matching: .any)["generatedPublicKey"].waitForExistence(timeout: 10))
        snap("EditSshKey")
        app.buttons["save"].tap()
        XCTAssertTrue(element(app, containing: "ssh-ed25519").waitForExistence(timeout: Self.slow))
        XCTAssertTrue(app.staticTexts["privateKey-value"].exists)
        snap("NewSshKey")
        back(app)

        addEntry(app, .host)
        type(into: app.textFields["edit-title"], "Phone server")
        type(into: app.textFields["edit-hostname"], "phone.example")
        type(into: app.textFields["edit-port"], "2200")
        type(into: app.textFields["edit-hostUsername"], "ops")
        app.descendants(matching: .any)["edit-sshKey"].firstMatch.tap()
        guard let key = menuItem(app, "Phone key") else {
            return XCTFail("The new key is not offered for the host")
        }
        key.tap()
        snap("EditHost")
        app.buttons["save"].tap()
        XCTAssertTrue(element(app, containing: "ssh ops@phone.example -p 2200").waitForExistence(timeout: Self.slow))
        XCTAssertTrue(element(app, containing: "Phone key").exists)
        snap("NewHost")
        back(app)

        search(app, "Phone")
        XCTAssertTrue(entry(app, "Phone server").waitForExistence(timeout: 10))
        XCTAssertTrue(entry(app, "Phone key").exists)
    }

    func testEditingKeepsOtherFieldsAndBuildsHistory() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
        open(app, "Mail")
        XCTAssertTrue(element(app, containing: "owner@example.test").waitForExistence(timeout: 30))

        edit(app) {
            replaceText(in: app.textFields["edit-title"], with: "Mail box")
            app.buttons["edit-password-reveal"].tap()
            replaceText(in: app.textFields["edit-password"], with: "mail-password-2")
        }
        XCTAssertTrue(app.navigationBars["Mail box"].waitForExistence(timeout: Self.slow))
        edit(app) {
            app.buttons["edit-password-reveal"].tap()
            replaceText(in: app.textFields["edit-password"], with: "mail-password-3")
            snap("EditPassword")
        }

        let newest = app.buttons["history-0-reveal"]
        XCTAssertTrue(newest.waitForExistence(timeout: Self.slow))
        XCTAssertTrue(app.buttons["history-1-reveal"].exists)
        newest.tap()
        XCTAssertTrue(waitFor(app.staticTexts["history-0-value"], label: "mail-password-2"))
        app.buttons["password-reveal"].tap()
        XCTAssertTrue(waitFor(app.staticTexts["password-value"], label: "mail-password-3"))
        XCTAssertTrue(element(app, containing: "owner@example.test").exists)
        XCTAssertTrue(element(app, containing: "mail.example").exists)
        snap("HistoryAfterEdits")

        back(app)
        search(app, "Mail")
        XCTAssertTrue(entry(app, "Mail box").waitForExistence(timeout: 10))
    }

    // MARK: - One-time codes, groups and trash

    func testPastedTotpLinkSetsUpACode() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))
        open(app, "Mail")
        XCTAssertTrue(element(app, containing: "owner@example.test").waitForExistence(timeout: 30))
        XCTAssertFalse(app.staticTexts["totp-value"].exists)

        edit(app) {
            // A multi-line text field: it may be a text view to XCUITest.
            let field = app.descendants(matching: .any)["edit-totp"].firstMatch
            scrollTo(field, in: app)
            type(into: field, "not-a-key!")
            XCTAssertTrue(app.descendants(matching: .any)["totpError"].waitForExistence(timeout: 10))
            XCTAssertFalse(app.buttons["save"].isEnabled)
            replaceText(in: field, with: "otpauth://totp/Example%20Mail:owner@example.test?secret=JBSWY3DPEHPK3PXP&issuer=Example%20Mail")
            let preview = app.descendants(matching: .any)["totpPreview"]
            XCTAssertTrue(preview.waitForExistence(timeout: 10))
            XCTAssertTrue(element(app, containing: "Example Mail").exists)
            snap("EditTotp")
        }

        let code = app.staticTexts["totp-value"]
        XCTAssertTrue(code.waitForExistence(timeout: Self.slow))
        XCTAssertEqual(code.label.filter(\.isNumber).count, 6)
        snap("TotpAdded")

        edit(app) {
            let remove = app.buttons["totpRemove"]
            scrollTo(remove, in: app)
            remove.tap()
        }
        XCTAssertTrue(waitUntil(timeout: Self.slow) { !app.staticTexts["totp-value"].exists })
    }

    func testGroupsAreCreatedRenamedFilledAndDeleted() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))

        app.buttons["groups"].tap()
        XCTAssertTrue(app.buttons["group-Work"].waitForExistence(timeout: 10))
        app.buttons["addGroup"].tap()
        type(into: app.textFields["groupName"], "Personal")
        app.buttons["saveGroup"].tap()
        XCTAssertTrue(app.buttons["group-Personal"].waitForExistence(timeout: 10))
        snap("Groups")
        app.buttons["doneGroups"].tap()

        let mail = entry(app, "Mail")
        XCTAssertTrue(mail.waitForExistence(timeout: 10))
        mail.press(forDuration: 1.2)
        guard let move = menuItem(app, "Move to group") else { return XCTFail("No Move to group item") }
        move.tap()
        guard let personal = menuItem(app, "Personal") else { return XCTFail("The new group is not offered") }
        personal.tap()

        filter(app, group: "Personal")
        XCTAssertTrue(app.navigationBars["Personal"].waitForExistence(timeout: 10))
        XCTAssertTrue(entry(app, "Mail").waitForExistence(timeout: 10))
        XCTAssertFalse(entry(app, "GitHub").exists)
        snap("GroupFilter")

        app.buttons["groups"].tap()
        let group = app.buttons["group-Personal"]
        XCTAssertTrue(group.waitForExistence(timeout: 10))
        group.tap()
        replaceText(in: app.textFields["groupName"], with: "Home")
        app.buttons["saveGroup"].tap()
        let renamed = app.buttons["group-Home"]
        XCTAssertTrue(renamed.waitForExistence(timeout: 10))
        renamed.swipeLeft()
        app.buttons["Delete"].firstMatch.tap()
        let confirm = app.buttons["confirmDeleteGroup"].firstMatch
        XCTAssertTrue(confirm.waitForExistence(timeout: 10))
        confirm.tap()
        XCTAssertTrue(waitUntil { !app.buttons["group-Home"].exists })
        app.buttons["doneGroups"].tap()

        // The filter falls back to every entry, and the entry of the deleted group stays.
        XCTAssertTrue(app.navigationBars["Vault"].waitForExistence(timeout: 10))
        XCTAssertTrue(entry(app, "Mail").waitForExistence(timeout: 10))
        XCTAssertTrue(entry(app, "GitHub").exists)
    }

    func testTrashedEntriesAreRestoredOrDeletedForGood() {
        let app = launch(fixture: true)
        unlock(app)
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: Self.slow))

        // GitHub is in the Work group: it goes to the trash from its page and comes back into Work.
        open(app, "GitHub")
        let trashEntry = app.buttons["trashEntry"]
        scrollTo(trashEntry, in: app)
        trashEntry.tap()
        let confirm = app.buttons["confirmTrash"].firstMatch
        XCTAssertTrue(confirm.waitForExistence(timeout: 10))
        confirm.tap()
        XCTAssertTrue(app.searchFields.firstMatch.waitForExistence(timeout: 10))
        clearSearch(app)
        XCTAssertTrue(waitUntil { !self.entry(app, "GitHub").exists })

        // Mail goes by a swipe and is deleted for good.
        let mail = entry(app, "Mail")
        XCTAssertTrue(mail.waitForExistence(timeout: 10))
        mail.swipeLeft()
        app.buttons["Move to trash"].firstMatch.tap()
        XCTAssertTrue(waitUntil { !self.entry(app, "Mail").exists })

        // Old card goes the same way; in the trash it is deleted by a swipe, which asks first.
        search(app, "Old card")
        let card = entry(app, "Old card")
        XCTAssertTrue(card.waitForExistence(timeout: 10))
        card.swipeLeft()
        app.buttons["Move to trash"].firstMatch.tap()
        XCTAssertTrue(waitUntil { !self.entry(app, "Old card").exists })
        clearSearch(app)

        app.buttons["trash"].tap()
        let github = app.buttons["trash-GitHub"]
        XCTAssertTrue(github.waitForExistence(timeout: 10))
        XCTAssertTrue(app.buttons["trash-Mail"].exists)
        XCTAssertTrue(element(app, containing: "Work").exists)
        snap("Trash")

        // The dialog of an entry is its confirmation: Delete for good there deletes it.
        app.buttons["trash-Mail"].tap()
        let purgeEntry = app.buttons["purgeEntry"].firstMatch
        XCTAssertTrue(purgeEntry.waitForExistence(timeout: 10))
        purgeEntry.tap()
        XCTAssertTrue(waitUntil { !app.buttons["trash-Mail"].exists })

        let oldCard = app.buttons["trash-Old card"]
        XCTAssertTrue(oldCard.exists)
        oldCard.swipeLeft()
        app.buttons["Delete"].firstMatch.tap()
        let purge = app.buttons["confirmPurge"].firstMatch
        XCTAssertTrue(purge.waitForExistence(timeout: 10))
        purge.tap()
        XCTAssertTrue(waitUntil { !app.buttons["trash-Old card"].exists })

        github.tap()
        let restore = app.buttons["restoreEntry"].firstMatch
        XCTAssertTrue(restore.waitForExistence(timeout: 10))
        XCTAssertTrue(restore.label.contains("Work"), "Restore says \(restore.label)")
        restore.tap()
        XCTAssertTrue(app.staticTexts["The trash is empty"].waitForExistence(timeout: 10))
        app.buttons["doneTrash"].tap()

        filter(app, group: "Work")
        XCTAssertTrue(entry(app, "GitHub").waitForExistence(timeout: 10))
        clearSearch(app)
        search(app, "Mail")
        XCTAssertTrue(waitUntil { !self.entry(app, "Mail").exists })
        clearSearch(app)
        search(app, "Old card")
        XCTAssertTrue(waitUntil { !self.entry(app, "Old card").exists })
    }

    // MARK: - Helpers

    /// Picks a group in the sort and filter menu.
    private func filter(_ app: XCUIApplication, group: String) {
        app.buttons["sortMenu"].tap()
        // The pickers of this menu are inline: the group names are items of the menu itself.
        let item = app.descendants(matching: .any)[group].firstMatch
        XCTAssertTrue(item.waitForExistence(timeout: 10), "No filter for \(group)")
        item.tap()
    }

    private func clearSearch(_ app: XCUIApplication) {
        let clear = app.searchFields.firstMatch.buttons["Clear text"]
        if clear.exists { clear.tap() }
    }

    /// Scrolls the form or list until `element` is on screen.
    private func scrollTo(_ element: XCUIElement, in app: XCUIApplication) {
        // Lists create rows as they scroll in, so the element may not exist until it is near the screen.
        var swipes = 0
        while !(element.exists && element.isHittable) && swipes < 8 {
            app.swipeUp()
            swipes += 1
        }
        XCTAssertTrue(element.exists && element.isHittable, "\(element) is not on screen")
    }

    private func launch(fixture: Bool = false, importFixture: Bool = false, reset: Bool = true,
                        appearance: String? = nil, environment: [String: String] = [:]) -> XCUIApplication {
        let app = XCUIApplication()
        if reset {
            app.launchEnvironment["ERAPKEY_RESET"] = "1"
        }
        if fixture {
            app.launchEnvironment["ERAPKEY_FIXTURE"] = "1"
            app.launchEnvironment["ERAPKEY_FIXTURE_PASSWORD"] = Self.fixturePassword
        }
        if importFixture {
            app.launchEnvironment["ERAPKEY_IMPORT_FIXTURE"] = "1"
        }
        if let appearance {
            app.launchEnvironment["ERAPKEY_APPEARANCE"] = appearance
        }
        app.launchEnvironment.merge(environment) { _, new in new }
        app.launch()
        return app
    }

    private func addEntry(_ app: XCUIApplication, _ kind: Kind) {
        app.buttons["addEntry"].tap()
        let item = app.buttons["add-\(kind.rawValue)"]
        XCTAssertTrue(item.waitForExistence(timeout: 10), "No add item for \(kind)")
        item.tap()
        XCTAssertTrue(app.textFields["edit-title"].waitForExistence(timeout: 10))
    }

    /// An item of an open menu or menu picker.
    private func menuItem(_ app: XCUIApplication, _ title: String) -> XCUIElement? {
        let candidates = [app.buttons[title], app.menuItems[title], app.cells[title]]
        let deadline = Date.now.addingTimeInterval(10)
        while Date.now < deadline {
            if let found = candidates.first(where: { $0.firstMatch.exists }) { return found.firstMatch }
            RunLoop.current.run(until: Date.now.addingTimeInterval(0.25))
        }
        return nil
    }

    enum Kind: String {
        case login = "Login", card = "Card", host = "Host", sshKey = "SshKey"
    }

    /// Opens the editor of the open entry, waits until it has read the entry, runs `changes` and saves.
    private func edit(_ app: XCUIApplication, _ changes: () -> Void) {
        app.buttons["edit"].tap()
        let save = app.buttons["save"]
        XCTAssertTrue(save.waitForExistence(timeout: 10))
        XCTAssertTrue(waitUntil { save.isEnabled })
        changes()
        save.tap()
        XCTAssertTrue(waitUntil(timeout: Self.slow) { !save.exists }, "The editor did not close")
    }

    /// Puts the caret at the end of the field, deletes what it holds and types `text`.
    private func replaceText(in field: XCUIElement, with text: String) {
        XCTAssertTrue(field.waitForExistence(timeout: 10), "\(field) did not appear")
        field.coordinate(withNormalizedOffset: CGVector(dx: 0.97, dy: 0.5)).tap()
        let current = (field.value as? String) ?? ""
        field.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: current.count + 2) + text)
    }

    private func waitUntil(timeout: TimeInterval = 10, _ condition: @escaping () -> Bool) -> Bool {
        let deadline = Date.now.addingTimeInterval(timeout)
        while Date.now < deadline {
            if condition() { return true }
            RunLoop.current.run(until: Date.now.addingTimeInterval(0.25))
        }
        return condition()
    }

    private func unlock(_ app: XCUIApplication, password: String = ErapkeyUITests.fixturePassword) {
        type(into: app.secureTextFields["password"], password)
        app.buttons["unlock"].tap()
    }

    private func type(into field: XCUIElement, _ text: String) {
        XCTAssertTrue(field.waitForExistence(timeout: Self.slow), "\(field) did not appear")
        field.tap()
        field.typeText(text)
    }

    /// Types one key at a time, so a field that reformats on every change sees each key on its own.
    private func typeKeys(into field: XCUIElement, _ text: String) {
        XCTAssertTrue(field.waitForExistence(timeout: Self.slow), "\(field) did not appear")
        field.tap()
        for key in text {
            field.typeText(String(key))
        }
    }

    private func expectValue(of field: XCUIElement, _ expected: String,
                             file: StaticString = #filePath, line: UInt = #line) {
        let reached = waitUntil(timeout: 5) { field.value as? String == expected }
        XCTAssertTrue(reached, "Expected \"\(expected)\", the field holds \"\(field.value as? String ?? "nil")\"",
                      file: file, line: line)
    }

    /// A copyable row is one button whose label joins its title and value.
    private func element(_ app: XCUIApplication, containing text: String) -> XCUIElement {
        app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS %@", text)).firstMatch
    }

    private func entry(_ app: XCUIApplication, _ title: String) -> XCUIElement {
        app.descendants(matching: .any)["entry-\(title)"].firstMatch
    }

    /// Opens an entry through search, so it does not matter whether its row is on screen.
    private func open(_ app: XCUIApplication, _ title: String) {
        search(app, title)
        let row = entry(app, title)
        XCTAssertTrue(row.waitForExistence(timeout: 10), "No entry \(title)")
        row.tap()
    }

    private func search(_ app: XCUIApplication, _ text: String) {
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 10))
        field.tap()
        let clear = field.buttons["Clear text"]
        if clear.exists {
            clear.tap()
        }
        field.typeText(text)
    }

    private func back(_ app: XCUIApplication) {
        app.navigationBars.buttons.element(boundBy: 0).tap()
    }

    private func waitFor(_ element: XCUIElement, label: String, timeout: TimeInterval = 10) -> Bool {
        let predicate = NSPredicate(format: "label == %@", label)
        let expectation = XCTNSPredicateExpectation(predicate: predicate, object: element)
        return XCTWaiter().wait(for: [expectation], timeout: timeout) == .completed
    }

    private func snap(_ name: String) {
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
