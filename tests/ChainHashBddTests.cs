using Coeurva.Api.Services;

namespace Coeurva.Api.Tests;

/// <summary>
/// BDD scenarios for cryptographic chain integrity on Invoice and JournalEntry sequences.
///
///   Scenario 1 — Chain continuity: 3 sequential inserts produce a valid linked chain
///   Scenario 2 — Broken chain detection: direct DB update on any field is caught;
///                records after the break are marked "unknown"
///   Scenario 3 — Genesis: first record uses the GENESIS constant as previous hash
///   Scenario 4 — Determinism: same inputs always produce the same hash
///   Scenario 5 — Verify response: per-record status list; first broken link identified
/// </summary>
public class ChainHashBddTests
{
    // ChainHashService.VerifyChainAsync needs DapperContext; the hash-only tests don't.
    private readonly ChainHashService _svc = new(null!);

    // ── Scenario 1: Chain continuity after 3 sequential inserts ──────────────

    [Fact]
    public void Scenario1_ThreeSequentialInserts_FormAValidChain()
    {
        // Given: three invoice records inserted in sequence for the same tenant
        var now = DateTimeOffset.UtcNow;

        var id1 = Guid.NewGuid().ToString();
        var hash1 = _svc.ComputeHash(id1, "INV-0001", 1000m, now, ChainHashService.Genesis);

        var id2 = Guid.NewGuid().ToString();
        var hash2 = _svc.ComputeHash(id2, "INV-0002", 2000m, now.AddSeconds(1), hash1);

        var id3 = Guid.NewGuid().ToString();
        var hash3 = _svc.ComputeHash(id3, "INV-0003", 3000m, now.AddSeconds(2), hash2);

        // When: we re-verify each link in the chain
        var recomputed1 = _svc.ComputeHash(id1, "INV-0001", 1000m, now, ChainHashService.Genesis);
        var recomputed2 = _svc.ComputeHash(id2, "INV-0002", 2000m, now.AddSeconds(1), hash1);
        var recomputed3 = _svc.ComputeHash(id3, "INV-0003", 3000m, now.AddSeconds(2), hash2);

        // Then: each hash matches its recomputed value — chain is intact
        Assert.Equal(hash1, recomputed1);
        Assert.Equal(hash2, recomputed2);
        Assert.Equal(hash3, recomputed3);
    }

    [Fact]
    public void Scenario1_ChainHashes_AreDistinct()
    {
        var now = DateTimeOffset.UtcNow;
        var hash1 = _svc.ComputeHash(Guid.NewGuid().ToString(), "INV-0001", 100m, now, ChainHashService.Genesis);
        var hash2 = _svc.ComputeHash(Guid.NewGuid().ToString(), "INV-0002", 200m, now.AddSeconds(1), hash1);
        var hash3 = _svc.ComputeHash(Guid.NewGuid().ToString(), "INV-0003", 300m, now.AddSeconds(2), hash2);

        Assert.NotEqual(hash1, hash2);
        Assert.NotEqual(hash2, hash3);
        Assert.NotEqual(hash1, hash3);
    }

    // ── Scenario 2: Broken chain detection ───────────────────────────────────

    [Fact]
    public void Scenario2_TamperedStoredHash_IsDetectedOnRecompute()
    {
        // Given: a valid two-record chain
        var now = DateTimeOffset.UtcNow;
        var id1 = Guid.NewGuid().ToString();
        var id2 = Guid.NewGuid().ToString();

        var hash1 = _svc.ComputeHash(id1, "INV-0001", 500m, now, ChainHashService.Genesis);
        var hash2 = _svc.ComputeHash(id2, "INV-0002", 600m, now.AddSeconds(1), hash1);

        // When: an attacker modifies hash1 in the database directly
        // Flip the last hex char (0–9 → 'f', a–f → '0') — guaranteed to differ from the original.
        var lastChar      = hash1[^1];
        var flipped       = (lastChar >= '0' && lastChar <= '9') ? 'f' : '0';
        var tamperedHash1 = hash1[..^1] + flipped;

        // Then: recomputing hash2 using the tampered hash1 yields a different value — break is detected
        var recomputed2WithTamper = _svc.ComputeHash(id2, "INV-0002", 600m, now.AddSeconds(1), tamperedHash1);
        Assert.NotEqual(hash2, recomputed2WithTamper);
    }

    [Fact]
    public void Scenario2_ChangedAmount_BreaksChain()
    {
        // Given: a valid chain record
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid().ToString();
        var originalHash = _svc.ComputeHash(id, "INV-0001", 1000m, now, ChainHashService.Genesis);

        // When: the amount is changed (e.g. fraudulent modification)
        var recomputedWithTamperedAmount = _svc.ComputeHash(id, "INV-0001", 1001m, now, ChainHashService.Genesis);

        // Then: the hash no longer matches — tampering is detectable
        Assert.NotEqual(originalHash, recomputedWithTamperedAmount);
    }

    [Fact]
    public void Scenario2_ChangedInvoiceNumber_BreaksChain()
    {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid().ToString();

        var originalHash = _svc.ComputeHash(id, "INV-0001", 1000m, now, ChainHashService.Genesis);
        var tamperedHash  = _svc.ComputeHash(id, "INV-9999", 1000m, now, ChainHashService.Genesis);

        Assert.NotEqual(originalHash, tamperedHash);
    }

    [Fact]
    public void Scenario2_ChangedIssuedDate_BreaksChain()
    {
        // The issued_date is part of the hash input — modifying it breaks the chain
        var id = Guid.NewGuid().ToString();
        var originalDate  = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var tamperedDate  = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);

        var originalHash = _svc.ComputeHash(id, "INV-0001", 1000m, originalDate, ChainHashService.Genesis);
        var tamperedHash = _svc.ComputeHash(id, "INV-0001", 1000m, tamperedDate, ChainHashService.Genesis);

        Assert.NotEqual(originalHash, tamperedHash);
    }

    // ── Scenario 3: Genesis record ────────────────────────────────────────────

    [Fact]
    public void Scenario3_FirstRecord_UsesGenesisConstant()
    {
        // Given: the first invoice for a new tenant (no prior records → previousHash = GENESIS)
        var id = Guid.NewGuid().ToString();
        var issuedDate = new DateTimeOffset(2026, 3, 15, 0, 0, 0, TimeSpan.Zero);

        // When: the hash is computed with GENESIS as previous
        var hash = _svc.ComputeHash(id, "INV-0001", 500m, issuedDate, ChainHashService.Genesis);

        // Then: the hash is well-formed (64 hex chars = SHA-256 output)
        Assert.Equal(64, hash.Length);
        Assert.Matches("^[0-9a-f]{64}$", hash);

        // And: a different previous-hash produces a different result
        var hashWithOtherPrev = _svc.ComputeHash(id, "INV-0001", 500m, issuedDate, "some_other_hash");
        Assert.NotEqual(hash, hashWithOtherPrev);
    }

    [Fact]
    public void Scenario3_GenesisConstant_HasExpectedValue()
    {
        Assert.Equal("COEURVA_CHAIN_GENESIS", ChainHashService.Genesis);
    }

    // ── Scenario 4: Determinism ───────────────────────────────────────────────

    [Fact]
    public void Scenario4_SameInputs_AlwaysProduceSameHash()
    {
        var id   = "550e8400-e29b-41d4-a716-446655440000";
        var date = new DateTimeOffset(2026, 1, 15, 10, 30, 0, TimeSpan.Zero);

        var hash1 = _svc.ComputeHash(id, "INV-0001", 1234.5678m, date, ChainHashService.Genesis);
        var hash2 = _svc.ComputeHash(id, "INV-0001", 1234.5678m, date, ChainHashService.Genesis);

        Assert.Equal(hash1, hash2);
    }

    [Fact]
    public void Scenario4_Hash_IsLowercaseHex()
    {
        var hash = _svc.ComputeHash(
            Guid.NewGuid().ToString(), "INV-0001", 100m,
            DateTimeOffset.UtcNow, ChainHashService.Genesis);

        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, hash.ToLowerInvariant());
    }

    // ── Scenario 5: Verify response — per-record status list ─────────────────

    [Fact]
    public void Scenario5_VerifyResult_ValidChain_AllRecordsAreValid()
    {
        // Given: 3 records forming a valid chain
        var now = DateTimeOffset.UtcNow;
        var id1 = Guid.NewGuid().ToString();
        var id2 = Guid.NewGuid().ToString();
        var id3 = Guid.NewGuid().ToString();

        var h1 = _svc.ComputeHash(id1, "INV-0001", 100m, now,                 ChainHashService.Genesis);
        var h2 = _svc.ComputeHash(id2, "INV-0002", 200m, now.AddSeconds(1), h1);
        var h3 = _svc.ComputeHash(id3, "INV-0003", 300m, now.AddSeconds(2), h2);

        // Simulate what VerifyChainAsync builds internally
        var records = SimulateVerify(
            [(id1, "INV-0001", 100m, now,                 h1),
             (id2, "INV-0002", 200m, now.AddSeconds(1), h2),
             (id3, "INV-0003", 300m, now.AddSeconds(2), h3)]);

        // Then: IsValid=true, all three records are "valid"
        Assert.True(records.IsValid);
        Assert.Equal(3, records.TotalRecords);
        Assert.Equal(0, records.FirstBrokenAt);
        Assert.All(records.Records, r => Assert.Equal(ChainRecordStatus.Valid, r.Status));
        Assert.Equal([1, 2, 3], records.Records.Select(r => r.SequencePosition));
    }

    [Fact]
    public void Scenario5_VerifyResult_BrokenAt2_Records3And4AreUnknown()
    {
        // Given: 4 records where record 2 has a tampered hash stored in the DB
        var now = DateTimeOffset.UtcNow;
        var id1 = Guid.NewGuid().ToString();
        var id2 = Guid.NewGuid().ToString();
        var id3 = Guid.NewGuid().ToString();
        var id4 = Guid.NewGuid().ToString();

        var h1      = _svc.ComputeHash(id1, "INV-0001", 100m, now,                 ChainHashService.Genesis);
        var h2real  = _svc.ComputeHash(id2, "INV-0002", 200m, now.AddSeconds(1), h1);
        var h2tampered = "ff" + h2real[2..]; // direct DB update — hash no longer matches content
        var h3      = _svc.ComputeHash(id3, "INV-0003", 300m, now.AddSeconds(2), h2real);
        var h4      = _svc.ComputeHash(id4, "INV-0004", 400m, now.AddSeconds(3), h3);

        var records = SimulateVerify(
            [(id1, "INV-0001", 100m, now,                 h1),
             (id2, "INV-0002", 200m, now.AddSeconds(1), h2tampered), // stored tampered hash
             (id3, "INV-0003", 300m, now.AddSeconds(2), h3),
             (id4, "INV-0004", 400m, now.AddSeconds(3), h4)]);

        // Then: chain is broken at position 2
        Assert.False(records.IsValid);
        Assert.Equal(2, records.FirstBrokenAt);
        Assert.NotNull(records.BrokenReason);
        Assert.Contains(id2, records.BrokenReason);

        // And: the per-record list reflects the correct statuses
        Assert.Equal(ChainRecordStatus.Valid,   records.Records[0].Status); // pos 1
        Assert.Equal(ChainRecordStatus.Broken,  records.Records[1].Status); // pos 2
        Assert.Equal(ChainRecordStatus.Unknown, records.Records[2].Status); // pos 3 — can't verify
        Assert.Equal(ChainRecordStatus.Unknown, records.Records[3].Status); // pos 4 — can't verify
    }

    [Fact]
    public void Scenario5_VerifyResult_EmptyTenant_ReturnsValidWithZeroRecords()
    {
        var result = SimulateVerify([]);

        Assert.True(result.IsValid);
        Assert.Equal(0, result.TotalRecords);
        Assert.Empty(result.Records);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Replicates the verification walk from ChainHashService.VerifyChainAsync
    /// without requiring a database connection — for pure-logic BDD tests.
    /// </summary>
    private ChainVerificationResult SimulateVerify(
        IReadOnlyList<(string Id, string Number, decimal Amount, DateTimeOffset Date, string? StoredHash)> rows)
    {
        if (rows.Count == 0)
            return new ChainVerificationResult(true, 0, 0, null, []);

        var records = new List<ChainRecordResult>(rows.Count);
        var previous = ChainHashService.Genesis;
        int firstBrokenAt = 0;
        string? brokenReason = null;

        for (var i = 0; i < rows.Count; i++)
        {
            var (id, number, amount, date, storedHash) = rows[i];
            var position = i + 1;

            if (firstBrokenAt > 0)
            {
                records.Add(new ChainRecordResult(position, id, ChainRecordStatus.Unknown, number, storedHash));
                continue;
            }

            var expected = _svc.ComputeHash(id, number, amount, date, previous);

            if (!string.Equals(storedHash, expected, StringComparison.OrdinalIgnoreCase))
            {
                firstBrokenAt = position;
                brokenReason  = $"Hash mismatch at position {position} (id={id}). Expected {expected}, stored {storedHash}.";
                records.Add(new ChainRecordResult(position, id, ChainRecordStatus.Broken, number, storedHash));
            }
            else
            {
                records.Add(new ChainRecordResult(position, id, ChainRecordStatus.Valid, number, storedHash));
                previous = storedHash!;
            }
        }

        return new ChainVerificationResult(
            IsValid: firstBrokenAt == 0,
            TotalRecords: rows.Count,
            FirstBrokenAt: firstBrokenAt,
            BrokenReason: brokenReason,
            Records: records);
    }
}
