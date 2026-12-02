namespace Veridoc.API.Feedback;

/// <summary>Excepción controlada cuando la base de datos no está disponible.</summary>
public sealed class DatabaseUnavailableException : Exception
{
    /// <summary>Inicializa la excepción con un mensaje interno para auditoría.</summary>
    public DatabaseUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
