namespace Astra.Application.Errors;

/// <summary>
/// Trägt einen bereits sicheren <see cref="AstraError"/> über eine Schichtgrenze, an der nur Exceptions
/// fließen können, etwa aus einem Provider durch das Agent Framework.
/// </summary>
/// <remarks>
/// Adapter, die diese Exception fangen, geben <see cref="Error"/> unverändert weiter, statt zu raten.
/// Für alle anderen Exceptions gilt weiterhin das Mapping aus docs/ERROR-HANDLING.md.
/// </remarks>
public sealed class AstraErrorException : Exception
{
    public AstraErrorException(AstraError error)
        : base(error?.Message)
    {
        ArgumentNullException.ThrowIfNull(error);
        Error = error;
    }

    public AstraErrorException(AstraError error, Exception innerException)
        : base(error?.Message, innerException)
    {
        ArgumentNullException.ThrowIfNull(error);
        Error = error;
    }

    public AstraError Error { get; }
}
