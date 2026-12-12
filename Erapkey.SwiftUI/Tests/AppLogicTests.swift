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
