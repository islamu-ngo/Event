# Organizer onboarding rollout authority

**Scope:** EVENT-6898, temporary `payments-organizer-connections` capability.

The deployment operator selects tenants, not users. The application cannot write
policy. A positive public discovery hint is not permission: native organizer
authorization and effective paid-event policy still decide whether a start is
available. Anonymous callers do not receive private discovery responses.

Each operation reads one immutable manifest. Missing configuration is intentional
dark policy; invalid policy and provider evaluation errors withhold exposure and
must not count as successful rollout observations. The OpenFeature adapter sends
no network traffic. Its scope is the server-resolved tenant, not a browser claim.
Only catalog-public keys and Boolean results cross the discovery boundary.

Version 1 bucketing hashes UTF-8 `v1:<flag-key>:<lowercase-D-tenant-guid>` with
SHA-256, reads the first unsigned 32 bits big-endian, and takes modulo 10,000.
Revision does not affect that calculation. Within an enabled deployment, a deny
beats an allow, an explicit allow beats the bucket, and the threshold comparison
is strict. Revision changes affect subsequent operations, not already admitted work.

Remove this gate after human review of a full clean release cycle at 100%.
Do not delete the underlying permission, tenant policy, accounting or recovery
checks. Expiry is an inventory defect for the owner, not a runtime switch.
