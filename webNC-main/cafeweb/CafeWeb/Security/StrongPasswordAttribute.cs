using System.ComponentModel.DataAnnotations;
using CafeWeb.Services;

namespace CafeWeb.Security;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class StrongPasswordAttribute : ValidationAttribute
{
    public int MinLength { get; set; } = PasswordSecurityService.MinimumPasswordLength;

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        var password = value as string;
        if (string.IsNullOrEmpty(password))
        {
            return ValidationResult.Success; // Let [Required] handle empty input.
        }

        var (isValid, errorMessage) = PasswordSecurityService.ValidateStrength(password, MinLength);
        return isValid
            ? ValidationResult.Success
            : new ValidationResult(errorMessage ?? ErrorMessage ?? "Mật khẩu chưa đạt yêu cầu bảo mật.");
    }
}
