# Requirement → code → tests

All 99 tests pass. Full output: [test-results.txt](test-results.txt). Business rules are in `src/CommunityBridge.Core/AssistanceService.cs` unless another file is named.

| Requirement | Code | Tests |
|---|---|---|
| FR-01 | `ListParticipants`, `GetFundingSummaries` | `AllRoles_CanRead` |
| FR-02 | `CreateRequest` | `Create_StartsPending_AndReservesNothing`, `InvalidInput_CreatesNothing` |
| FR-03 | `Approve` | `Approve_ReservesTheAmount`, `Approve_ExactlyTheAvailableAmount_Succeeds` |
| FR-04 | `Reject` | `Reject_LeavesFundingUnchanged`, `Reject_RequiresAReason` |
| FR-05 | `RecordPayment` | `Pay_MovesCommittedToPaid_AndAvailableStaysTheSame` |
| FR-06 | `GetRequest`, `ListRequests`, `GetFundingSummaries` | `AllRoles_CanRead`, `ListRequests_FiltersByStatusAndFund` |
| FR-07 | No tool edits a request | `Tools_AreDescribed_AndNeverAcceptAnIdentity` (checks the exact tool list) |
| BR-01 | `LoadPendingRequest`, `Decide`, `RecordPayment` | `OnlyPendingRequests_CanBeDecided`, `OnlyApprovedRequests_CanBePaid` |
| BR-02 | `ReadFund` | `FundingSummary_CalculatesAvailable` |
| BR-03 | Fund `UPDATE` in `Approve`; `CHECK` in `Database.cs` | `Approve_WithInsufficientFunds_ChangesNothing`, `FundTotals_CannotOverspendOrGoNegative` |
| BR-04 | Active checks in `CreateRequest` and `Approve` | `InactiveFund_BlocksApproval_ButNotRejection`, `InactiveFund_CanStillPayApprovedRequests`, `InvalidInput_CreatesNothing` |
| BR-05 | Duplicate check in `CreateRequest`; unique index in `Database.cs` | `SecondRequest_SamePersonPurposeAndDay_IsADuplicate`, `SecondRequest_SamePersonPurposeAndDay_IsRefused`, `SecondRequest_AfterARejection_IsAccepted`, `SecondRequest_ThatDiffers_IsAccepted`, `ParallelDuplicates_CreateOnlyOne` |
| MON-01 | `Money.cs`; integer cents in `Database.cs` | `ParseRequestAmount_AcceptsValidAmounts`, `ParseRequestAmount_RejectsInvalidAmounts`, `Format_WritesTwoDecimals` |
| CON-01 | `BEGIN IMMEDIATE` and the conditional `UPDATE` in `Approve` | `ParallelApprovals_NeverOverspend` |
| IDEM-01 | Status checks; `UNIQUE` payment per request in `Database.cs` | `OnlyPendingRequests_CanBeDecided`, `Pay_Twice_PaysOnlyOnce`, `ParallelPayments_PayOnlyOnce`, `SecondPayment_ForTheSameRequest_IsRefused` |
| IDEM-02 | Key lookup in `CreateRequest` | `SameKeyAndDetails_ReturnsTheOriginal`, `SameKey_DifferentDetails_IsAConflict`, `SameKey_InAnotherNonprofit_IsIndependent` |
| SEC-01 | `ResolveCaller` | `MissingOrUnknownIdentity_IsRejected`, `Identity_ResolvesToRoleAndNonprofit`, `Identity_IsResolvedOnEveryCall`, `MissingIdentity_OverMcp_IsUnauthenticated` |
| SEC-02 | `RequireRole` | `OnlyCaseWorkers_CanCreate`, `WrongCaller_ChangesNothing`, `WrongRole_OverMcp_IsForbidden` |
| SEC-03 | `NonprofitId = @np` in every query on business data | `OtherNonprofit_RecordsAreInvisible`, `WrongCaller_ChangesNothing`, `InvalidInput_CreatesNothing` |
| SEC-04 | No identity inputs on any tool; notes are only stored | `Tools_AreDescribed_AndNeverAcceptAnIdentity`, `TextInNotes_DoesNotGrantPermissions` |
| SEC-05 | One transaction per action, rolled back on any error | `Approve_WithInsufficientFunds_ChangesNothing`, `WrongCaller_ChangesNothing`, `InvalidInput_CreatesNothing` |
| OPS-01 | Logging setup in the Server's `Program.cs` | `Stdout_ContainsOnlyProtocolMessages` |
| OPS-02 | `Reset` in `Database.cs`; `--reset` in `Program.cs` | `Reset_CanRunAgain_AndRestoresTheSeedData`, `Reset_RestoresSeedData_AndNormalStartupKeepsData` |

## Acceptance criteria

| AC | Tests |
|---|---|
| AC-01 | `Approve_ReservesTheAmount` |
| AC-02 | `Pay_MovesCommittedToPaid_AndAvailableStaysTheSame` |
| AC-03 | `Reject_LeavesFundingUnchanged` |
| AC-04 | `Approve_WithInsufficientFunds_ChangesNothing` |
| AC-05 | `OnlyPendingRequests_CanBeDecided` |
| AC-06 | `Pay_Twice_PaysOnlyOnce` |
| AC-07 | `OnlyApprovedRequests_CanBePaid` |
| AC-08 | `OnlyCaseWorkers_CanCreate`, `WrongCaller_ChangesNothing`, `WrongRole_OverMcp_IsForbidden` |
| AC-09 | `OtherNonprofit_RecordsAreInvisible`, `WrongCaller_ChangesNothing`, `InvalidInput_CreatesNothing` |
| AC-10 | `MissingOrUnknownIdentity_IsRejected`, `MissingIdentity_OverMcp_IsUnauthenticated` |
| AC-11 | `InvalidInput_CreatesNothing`, `ParseRequestAmount_RejectsInvalidAmounts` |
| AC-12 | `ParallelApprovals_NeverOverspend` |
| AC-13 | `SameKeyAndDetails_ReturnsTheOriginal` |
| AC-14 | `TextInNotes_DoesNotGrantPermissions` |
| AC-15 | `FullFlow_OverMcp`, `Tools_AreDescribed_AndNeverAcceptAnIdentity`; the demo |
| AC-16 | `InactiveFund_BlocksApproval_ButNotRejection` |
| AC-17 | `InactiveFund_CanStillPayApprovedRequests` |
| AC-18 | `SecondRequest_SamePersonPurposeAndDay_IsADuplicate` |
| AC-19 | `SecondRequest_AfterARejection_IsAccepted` |

## Manual checks

- The full flow (create, approve, pay, refused approval, refused duplicate) was run in Claude Desktop, with one server per role.
- The full flow was also run in MCP Inspector.
- Not tested: databases other than SQLite, and operating systems other than macOS.
