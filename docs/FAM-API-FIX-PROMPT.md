# Claude Code prompt: FAM-A5 (API fix round after review)

```
FAM-A0…A4 is approved with a short fix round. Read docs/FAM-API-IMPLEMENTATION-REVIEW.md (copy it in) and
apply F1–F6 as one session, FAM-A5, on claude/relaxed-gates-rnwsiy.
The owner decision stands: the R3 merge-chain resolution is kept.

F1 Member death or departure while a sponsorship names the member:
   - IFamilyMemberUsageProbe also returns a LIVE count: Draft, Active and Suspended sponsorships naming the
     member, with their numbers. Finance implements it.
   - ChangeFamilyMemberStatus to Deceased or Left, and ChangeFamilyHead with oldHeadStatus Deceased or Left,
     return 409 FamilyMember.HasLiveSponsorship with args/extensions listing the sponsorships, e.g.
     «كفالات نشطة: 1 (SPN_000041)».
   - The resx text (ar and en) tells the user to suspend, complete or cancel the sponsorship first.
   Proof: an Active sponsorship naming the son → status Deceased → 409 with the list; cancel it through the
   API → 200. The same with the old head on a head change.

F2 A merged family (MergedIntoId set):
   - POST /members → 409 Family.AlreadyMerged;
   - a status change back to Active for one of its remaining members → 409 Family.AlreadyMerged;
   - editing those members' details stays allowed.
   Proof: add to merged B → 409; add to A → 201.

F3 DELETE /api/beneficiaries/{id}/members/{memberId} is gated on Inventory.Beneficiaries.Delete (Admin only,
   the BS-A4 rule), not Update. Add, edit and status keep Update. The catalog stays 203.
   Proof: InventoryManager → 403; Admin → 204.

F4 deploy/migrate/99-grants.sql: add REVOKE UPDATE ON ben."FamilyEvents" FROM ams_app (UPDATE only; the
   family delete needs DELETE). If check-ledgers supports an "UPDATE only" entry, add FamilyEvents to it.

F5 CreateBeneficiaryHandler: normalise every national ID first, then take ALL the NationalIdLock keys in one
   AdvisoryLock.AcquireXactAsync call, sorted. Only then run the per-member checks.

F6 FamilyMemberConfiguration: add a doc comment saying Status is the member's state and the convention
   IsActive is unused. In fam A1.1, assert that 0 members have IsActive = false.

Gates as before: build -warnaserror, format-check, check-resx (0 missing), check-ledgers,
check-readiness-lock, no pending model changes. Then run fam, bs and fin5 (add F1–F3 proofs to fam as A5.x)
and quote them.
Add PROGRESS ## FAM-A5, and update the web hand-off with the new 409 code and the delete permission. Commit,
push the session branch, and keep PR #34 a draft. Report the CI result. Never merge.
```
