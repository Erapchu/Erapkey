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

    // MARK: - Helpers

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
