# Feature flag lifecycle — EVENT-6898

For organizer onboarding the native admission boundary must precede the existing-account lookup as well as operation reservation. Existing accounts can mint fresh hosted links without creating another account operation; observing only operation counts misses that regression.

Use a controlled provider issuance ledger and an asynchronous barrier after reservation. A second invocation after disable must neither issue a new link nor move the first operation into manual reconciliation; the accepted response still binds to its original account. Client discovery is only a hint; synchronous HAL enumeration consumes an already-computed eligibility fact, not a blocking provider call.

See [operator obligations and ramp gates](../../../docs/internal/operations/organizer-onboarding-rollout.md). Green local tests are not rollout evidence.
