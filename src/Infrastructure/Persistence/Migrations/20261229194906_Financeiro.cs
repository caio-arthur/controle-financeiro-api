using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Financeiro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "categorias",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TitularId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Natureza = table.Column<int>(type: "INTEGER", nullable: false),
                    Nome = table.Column<string>(type: "TEXT", nullable: false),
                    NomeNormalizado = table.Column<string>(type: "TEXT", nullable: false),
                    Descricao = table.Column<string>(type: "TEXT", nullable: true),
                    Arquivada = table.Column<bool>(type: "INTEGER", nullable: false),
                    MetaMensalCentavos = table.Column<long>(type: "INTEGER", nullable: true),
                    Versao = table.Column<long>(type: "INTEGER", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CriadoPor = table.Column<Guid>(type: "TEXT", nullable: true),
                    AtualizadoEm = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AtualizadoPor = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_categorias", x => x.Id);
                    table.UniqueConstraint("AK_categorias_Id_TitularId_Natureza", x => new { x.Id, x.TitularId, x.Natureza });
                    table.CheckConstraint("CK_MetaNaoNegativa", "MetaMensalCentavos >= 0");
                });

            migrationBuilder.CreateTable(
                name: "lancamentos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    TitularId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CategoriaId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Natureza = table.Column<int>(type: "INTEGER", nullable: false),
                    Data = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ValorCentavos = table.Column<long>(type: "INTEGER", nullable: false),
                    Contraparte = table.Column<string>(type: "TEXT", nullable: true),
                    Observacao = table.Column<string>(type: "TEXT", nullable: true),
                    Origem = table.Column<int>(type: "INTEGER", nullable: false),
                    CanceladoEm = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Versao = table.Column<long>(type: "INTEGER", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CriadoPor = table.Column<Guid>(type: "TEXT", nullable: true),
                    AtualizadoEm = table.Column<DateTime>(type: "TEXT", nullable: true),
                    AtualizadoPor = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lancamentos", x => x.Id);
                    table.CheckConstraint("CK_InicioControle", "Data >= '2027-01-01'");
                    table.CheckConstraint("CK_ValorPositivo", "ValorCentavos > 0");
                    table.ForeignKey(
                        name: "FK_lancamentos_categorias_CategoriaId_TitularId_Natureza",
                        columns: x => new { x.CategoriaId, x.TitularId, x.Natureza },
                        principalTable: "categorias",
                        principalColumns: new[] { "Id", "TitularId", "Natureza" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_categorias_TitularId_Natureza_NomeNormalizado",
                table: "categorias",
                columns: new[] { "TitularId", "Natureza", "NomeNormalizado" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_lancamentos_CategoriaId_TitularId_Natureza",
                table: "lancamentos",
                columns: new[] { "CategoriaId", "TitularId", "Natureza" });

            migrationBuilder.CreateIndex(
                name: "IX_lancamentos_TitularId_Data_Natureza_CategoriaId",
                table: "lancamentos",
                columns: new[] { "TitularId", "Data", "Natureza", "CategoriaId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "lancamentos");

            migrationBuilder.DropTable(
                name: "categorias");
        }
    }
}
