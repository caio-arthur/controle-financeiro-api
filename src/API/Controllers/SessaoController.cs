using Microsoft.AspNetCore.Mvc;
using Application.Common.Models;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace API.Controllers;

[ApiController]
[Route("api/v1/sessao")]
[EnableRateLimiting("PoliticaPadrao")]
public sealed class SessaoController(IConfiguration config) : ControllerBase
{
    [HttpPost]
    public IActionResult Entrar([FromBody] Credenciais dados)
    {
        var chave = config["Titular:Chave"];
        if (!Guid.TryParse(config["Titular:Id"], out var id) || id == Guid.Empty ||
            string.IsNullOrWhiteSpace(chave) || chave.Length < 32 || string.IsNullOrEmpty(dados.Chave) ||
            !CryptographicOperations.FixedTimeEquals(Hash(chave), Hash(dados.Chave)))
            return Unauthorized(Resposta.Failure(Erro.Unauthorized));

        var identidade = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "Bearer");
        return SignIn(new ClaimsPrincipal(identidade), "Bearer");
    }

    private static byte[] Hash(string valor) => SHA256.HashData(Encoding.UTF8.GetBytes(valor));

    public record Credenciais(string Chave);
}
