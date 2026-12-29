using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Inicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "infra");

            migrationBuilder.CreateTable(
                name: "auditoria_registros",
                schema: "infra",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    entidade = table.Column<string>(type: "TEXT", nullable: true),
                    acao = table.Column<int>(type: "INTEGER", nullable: false),
                    chave_primaria = table.Column<string>(type: "TEXT", nullable: true),
                    valores_antigos = table.Column<string>(type: "jsonb", nullable: true),
                    valores_novos = table.Column<string>(type: "jsonb", nullable: true),
                    data_hora = table.Column<DateTime>(type: "TEXT", nullable: false),
                    usuario_id = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_auditoria_registros", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "outbox_mensagens",
                schema: "infra",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    tipo = table.Column<string>(type: "TEXT", nullable: true),
                    conteudo = table.Column<string>(type: "TEXT", nullable: true),
                    data_criacao = table.Column<DateTime>(type: "TEXT", nullable: false),
                    data_processamento = table.Column<DateTime>(type: "TEXT", nullable: true),
                    erro = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_mensagens", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "penalidade_usuarios",
                schema: "infra",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "TEXT", nullable: false),
                    identificador = table.Column<string>(type: "TEXT", nullable: true),
                    quantidade_strikes = table.Column<int>(type: "INTEGER", nullable: false),
                    bloqueado_ate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    banido_permanentemente = table.Column<bool>(type: "INTEGER", nullable: false),
                    data_ultimo_strike = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_penalidade_usuarios", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_penalidade_usuarios_identificador",
                schema: "infra",
                table: "penalidade_usuarios",
                column: "identificador",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "auditoria_registros",
                schema: "infra");

            migrationBuilder.DropTable(
                name: "outbox_mensagens",
                schema: "infra");

            migrationBuilder.DropTable(
                name: "penalidade_usuarios",
                schema: "infra");
        }
    }
}
