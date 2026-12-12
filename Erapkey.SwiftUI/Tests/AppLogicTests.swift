import UIKit
import XCTest
@testable import Erapkey

/// Swift-side logic that does not need Core: pasteboard options, formatting, decoding the bridge contract.
final class ClipboardTests: XCTestCase {
    func testCopiesLocalOnlyWithAThirtySecondExpiry() {
        let now = Date(timeIntervalSince1970: 1_000)

        let options = Clipboard.options(now: now)

        XCTAssertEqual(options[.localOnly] as? Bool, true)
        XCTAssertEqual(options[.expirationDate] as? Date, now.addingTimeInterval(30))
    }
}

final class FormattingTests: XCTestCase {
    func testOneTimeCodesAreSplitInHalves() {
        XCTAssertEqual(TotpRow.grouped("123456"), "123 456")
        XCTAssertEqual(TotpRow.grouped("12345678"), "1234 5678")
        XCTAssertEqual(TotpRow.grouped("12345"), "12345")
    }

    func testWebsitesOpenOverHttps() {
        XCTAssertEqual(WebAddress.url("github.com")?.absoluteString, "https://github.com")
        XCTAssertEqual(WebAddress.url("http://router.local/admin")?.absoluteString, "http://router.local/admin")
        XCTAssertNil(WebAddress.url("ftp://files.example"))
        XCTAssertNil(WebAddress.url(""))
    }
}

final class ContractTests: XCTestCase {
    func testRowsDecodeAndUnknownKindsFallBack() throws {
        let json = """
        {"ok":true,"result":{"sort":"Name","order":"Descending","total":1,"groups":[],"items":[
          {"id":"0f8fad5b-d9cb-469f-a165-70867728950e","kind":"Passkey","title":"Mail","subtitle":"me",
           "header":"M","createdAt":1000,"modifiedAt":2000,"hasTotp":false}]}}
        """

        let response = try JSONDecoder().decode(BridgeResponse<EntryList>.self, from: Data(json.utf8))

        let row = try XCTUnwrap(response.result?.items.first)
        XCTAssertEqual(row.kind, .login)
        XCTAssertEqual(row.modifiedAt.coreDate, Date(timeIntervalSince1970: 2))
        XCTAssertEqual(response.result?.order, .descending)
    }

    func testErrorsDecode() throws {
        let json = #"{"ok":false,"error":{"code":"wrong_password","message":"no"}}"#

        let response = try JSONDecoder().decode(BridgeResponse<Empty>.self, from: Data(json.utf8))

        XCTAssertFalse(response.ok)
        XCTAssertEqual(response.error?.code, CoreError.wrongPassword)
    }

    func testSettingsPatchSendsOnlyWhatChanged() throws {
        let data = try JSONEncoder().encode(SettingsPatch(order: .descending))

        XCTAssertEqual(String(decoding: data, as: UTF8.self), #"{"order":"Descending"}"#)
    }

    func testRequestsWithoutArgumentsLeaveArgsOut() throws {
        let data = try JSONEncoder().encode(BridgeRequest<NoArgs>(cmd: "app.info", args: nil))

        XCTAssertEqual(String(decoding: data, as: UTF8.self), #"{"cmd":"app.info"}"#)
    }
}

final class CardFormatTests: XCTestCase {
    func testNumbersAreGroupedAsCoreGroupsThem() {
        XCTAssertEqual(CardFormat.number("4111111111111111"), "4111 1111 1111 1111")
        XCTAssertEqual(CardFormat.number("4111-1111 11"), "4111 1111 11")
        XCTAssertEqual(CardFormat.number("378282246310005"), "3782 822463 10005")
        XCTAssertEqual(CardFormat.number("3782822463100051"), "3782 8224 6310 0051")
        XCTAssertEqual(CardFormat.number("12345678901234567890"), "1234 5678 9012 3456 789")
        XCTAssertEqual(CardFormat.number("abc"), "")
    }

    func testExpiryIsTypedAsMonthAndYear() {
        XCTAssertEqual(CardFormat.expiry("1", typing: true), "1")
        XCTAssertEqual(CardFormat.expiry("12", typing: true), "12/")
        XCTAssertEqual(CardFormat.expiry("12", typing: false), "12")
        XCTAssertEqual(CardFormat.expiry("4", typing: true), "04/")
        XCTAssertEqual(CardFormat.expiry("13", typing: true), "1")
        XCTAssertEqual(CardFormat.expiry("1230", typing: true), "12/30")
        XCTAssertEqual(CardFormat.expiry("12/305", typing: true), "12/30")
    }
}

final class EntryDraftTests: XCTestCase {
    func testEditSendsOnlyChangedFields() throws {
        let original = EntryDraft(title: "GitHub", notes: "work", username: "octo", password: "one", website: "github.com")
        var draft = original
        draft.password = "two"

        let patch = draft.patch(from: original, kind: .login)
        let json = String(decoding: try JSONEncoder().encode(patch), as: UTF8.self)

        XCTAssertEqual(json, #"{"login":{"password":"two"}}"#)
    }

    func testClearingAFieldSendsAnEmptyString() {
        let original = EntryDraft(title: "Router", hostname: "router.local", port: "2222", sshKeyId: UUID())
        var draft = original
        draft.port = ""
        draft.sshKeyId = nil

        let host = draft.patch(from: original, kind: .host).host

        XCTAssertEqual(host?.port, 22)
        XCTAssertEqual(host?.sshKeyId, UUID.none)
        XCTAssertNil(host?.hostname)
    }

    func testNewEntriesSendWhatWasFilledIn() {
        let draft = EntryDraft(title: "Travel", number: "4111 1111 1111 1111", brand: .mir)

        let patch = draft.patch(from: nil, kind: .card)

        XCTAssertEqual(patch.title, "Travel")
        XCTAssertEqual(patch.card?.number, "4111 1111 1111 1111")
        XCTAssertEqual(patch.card?.brand, .mir)
        XCTAssertNil(patch.card?.cvv)
        XCTAssertNil(patch.login)
        XCTAssertNil(patch.groupId)
    }
}
