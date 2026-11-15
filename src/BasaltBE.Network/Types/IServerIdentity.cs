namespace BasaltBE.Network.Types;

public interface IServerIdentity : IDisposable {
    string AddAssertion(string answerSdp);
}
