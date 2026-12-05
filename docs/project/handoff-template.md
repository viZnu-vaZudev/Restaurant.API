# Agent handoff

Use the same field names in native messages and durable records. The sender supplies assignment fields and the recipient adds acknowledgment, status, and evidence. Link immutable references where available.

| Field | Value |
| --- | --- |
| Format version | 1 |
| Work ID and issue | |
| Sender and recipient roles | |
| Selected specialist and routing rationale | |
| Delegation mode and native task identifier | |
| Role profile and skill source paths | |
| Timestamp (UTC ISO 8601) | |
| State | assigned, acknowledged, blocked, or delivered |
| Requirement ID and version | |
| Verified human approval source and requirement reference | |
| Canonical upstream and verified base SHA | |
| AI fork and dedicated feature branch | |
| Intended PR base and head | |
| Allowed paths | |
| Inputs and dependencies | |
| API contract revision and landing order, if applicable | |
| Expected output | |
| Acceptance criteria and required checks | |
| Blockers or questions for the BA | |
| Result commit SHA | |
| Evidence links and check outcomes | |
| Checkpoint and next action | |
| Actual token consumption, when available | |
| Next responsible role | |

A blocked recipient identifies the missing input and does not exceed scope. QA and review handoffs identify the exact inspected commit, command or review method, and outcome. Keep credentials and sensitive output out of handoffs.
