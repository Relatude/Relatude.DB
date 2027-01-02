namespace Relatude.DB.NodeServer.Operations;

/// <summary>A call refused for a reason its caller may read and act on, with the HTTP status that says what kind.</summary>
public class OperationRefusedException(int status, string message) : Exception(message) {
    public int Status { get; } = status;
}
