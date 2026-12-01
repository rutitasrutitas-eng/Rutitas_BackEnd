using Rutitas.Application.RecurringIdempotency;
using System.Security.Cryptography;
using Xunit;

namespace Rutitas.UnitTests;

public sealed class RecurringIdempotencyC08Tests
{
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    private static readonly DateTimeOffset T = new(2026,12,1,0,0,0,TimeSpan.Zero);
    private static readonly CommandBinding B = new("account1", "synthetic", "CREATE_BOOKING", "trip1", new string('a',64));
    private string Token() => CandidateKeyRules.SignCandidate(B,"kid1",key,T);
    private KeyDecision Decide(string token, DateTimeOffset now, OperationEvidence? e = null, CommandBinding? b = null)
        => CandidateKeyRules.Evaluate(token,b ?? B,now,k => k == "kid1" ? key : null,e ?? new(EvidenceState.Missing));
    [Fact] public void ValidBeforeAdmissionBoundary() => Assert.Equal(KeyDecision.AdmitCandidate, Decide(Token(),T.AddHours(24).AddSeconds(-1)));
    [Fact] public void ExpiredAtBoundaryEvenAfterPurge() => Assert.Equal(KeyDecision.ResultUnknown, Decide(Token(),T.AddHours(24)));
    [Fact] public void ExpiredLongAfterPurge() => Assert.Equal(KeyDecision.ResultUnknown, Decide(Token(),T.AddDays(100)));
    [Fact] public void FutureIssueRejected() => Assert.Equal(KeyDecision.Invalid, Decide(Token(),T.AddSeconds(-1)));
    [Fact] public void UnresolvedNeverAdmitted() => Assert.Equal(KeyDecision.ResultUnknown, Decide(Token(),T.AddMinutes(1),new(EvidenceState.Unresolved)));
    [Fact] public void TerminalReplayAfterExpiry() => Assert.Equal(KeyDecision.ReplayCandidate, Decide(Token(),T.AddDays(3),new(EvidenceState.Terminal,T.AddHours(1))));
    [Fact] public void TerminalWindowBoundary() => Assert.Equal(KeyDecision.ResultUnavailable, Decide(Token(),T.AddDays(7).AddHours(1),new(EvidenceState.Terminal,T.AddHours(1))));
    [Fact] public void MissingTerminalTimeFailsClosed() => Assert.Equal(KeyDecision.ResultUnknown, Decide(Token(),T,new(EvidenceState.Terminal)));
    [Fact] public void FutureTerminalFailsClosed() => Assert.Equal(KeyDecision.ResultUnknown, Decide(Token(),T,new(EvidenceState.Terminal,T.AddMinutes(1))));
    [Fact] public void TamperingRejected() { var t=Token(); var i=t.LastIndexOf('.')+1; var changed=t[..i]+(t[i]=='A'?'B':'A')+t[(i+1)..]; Assert.Equal(KeyDecision.Invalid,Decide(changed,T)); }
    [Fact] public void RevokedOrUnknownKidRejected() => Assert.Equal(KeyDecision.Invalid,CandidateKeyRules.Evaluate(Token(),B,T,_=>null,new(EvidenceState.Missing)));
    [Fact] public void WrongSigningKeyRejected() => Assert.Equal(KeyDecision.Invalid,CandidateKeyRules.Evaluate(Token(),B,T,_=>RandomNumberGenerator.GetBytes(32),new(EvidenceState.Missing)));
    [Theory]
    [InlineData("account")][InlineData("environment")][InlineData("operation")][InlineData("resource")][InlineData("fingerprint")]
    public void BindingCannotBeReused(string change)
    {
        var b=change switch { "account"=>B with {Account="account2"}, "environment"=>B with {Environment="other"}, "operation"=>B with {Operation="CANCEL_BOOKING"}, "resource"=>B with {ResourceId="trip2"}, _=>B with {Fingerprint=new string('b',64)} };
        Assert.Equal(KeyDecision.BindingMismatch,Decide(Token(),T,b:b));
    }
    [Fact] public void CreatePublicationRequiresNoResource() { Assert.True(CandidateKeyRules.ValidBinding(B with {Operation="CREATE_PUBLICATION",ResourceId=null})); Assert.False(CandidateKeyRules.ValidBinding(B with {Operation="CREATE_PUBLICATION"})); }
    [Fact] public void OtherOperationsRequireResource() => Assert.False(CandidateKeyRules.ValidBinding(B with {ResourceId=null}));
    [Fact] public void UnresolvedMarkersNeverPurge() => Assert.False(CandidateKeyRules.MarkerMayBePurged(T.AddDays(100),T.AddDays(1),new(EvidenceState.Unresolved)));
    [Fact] public void MarkerUsesLaterAdmissionExpiry() { var e=new OperationEvidence(EvidenceState.Terminal,T.AddHours(1)); Assert.False(CandidateKeyRules.MarkerMayBePurged(T.AddDays(31).AddSeconds(-1),T.AddDays(1),e)); Assert.True(CandidateKeyRules.MarkerMayBePurged(T.AddDays(31),T.AddDays(1),e)); }
    [Fact] public void MarkerUsesLaterTerminalTime() { var e=new OperationEvidence(EvidenceState.Terminal,T.AddDays(2)); Assert.False(CandidateKeyRules.MarkerMayBePurged(T.AddDays(32).AddSeconds(-1),T.AddDays(1),e)); Assert.True(CandidateKeyRules.MarkerMayBePurged(T.AddDays(32),T.AddDays(1),e)); }
    [Fact] public void DistinctCandidateNonces() => Assert.NotEqual(Token(),Token());
}
