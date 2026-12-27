namespace Recruitment.Domain.Common;

/// <summary>
/// Thrown when an operation would leave a domain object in an invalid state.
/// </summary>
public class DomainException : Exception
{
    public DomainException(string message) : base(message)
    {
    }
}
