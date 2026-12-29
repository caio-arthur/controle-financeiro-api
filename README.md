## 🛠 Tech Stack

O projeto utiliza **.NET 10 LTS**, seguindo os princípios da **Clean Architecture** e **CQRS**:

- **Core:** .NET 10 LTS  
- **Arquitetura:** Clean Architecture + CQRS  
- **Banco de Dados:** SQLite (`sqlite.db`) com Entity Framework Core 10  
- **Mensageria Interna:** MediatR (Mediator Pattern)  
- **Consultas Dinâmicas:** Gridify  

---

## 🏗 Estrutura da Arquitetura

A solução é modularizada para garantir separação de responsabilidades:

| Camada        | Responsabilidade |
|---------------|------------------|
| **Domain (Core)** | Entidades, regras de negócio, enums e constantes. Sem dependências externas. |
| **Application**  | Casos de uso (Commands/Queries), DTOs e interfaces. Onde reside o CQRS. |
| **Infrastructure** | Implementação de acesso a dados (EF Core), migrations e serviços externos. |
| **API** | Pontos de entrada (endpoints), configuração de DI e workers. |

---

## 🚀 Como Executar

Execute na pasta api com o SDK .NET 10 e a ferramenta dotnet-ef 10.

```bash
dotnet build API.sln
dotnet run --project src/API --no-launch-profile --urls http://localhost:8080
```

Swagger: http://localhost:8080/swagger

A API aplica as migrações ao iniciar. O arquivo local fica em src/API/sqlite.db. Para alterar o caminho, defina ConnectionStrings__DefaultConnection com Data Source apontando para um diretório existente com permissão de escrita e Foreign Keys=True.

Com Docker Compose, execute docker compose up --build. O volume sqlite_data persiste /data/sqlite.db entre recriações do contêiner.

## Migrações

```bash
dotnet ef migrations add NomeDaMudanca -p src/Infrastructure -s src/API -o Persistence/Migrations
dotnet ef migrations has-pending-model-changes -p src/Infrastructure -s src/API
```

## API financeira v1

As consultas e gravações financeiras com corpo retornam `{"sucesso":true,"erro":null,"dados":...}`. Leia a lista, o registro ou o resumo em `dados`. Criações retornam 201 com Location. Cancelamentos retornam 204 sem corpo. Exemplo de falha com status 409:

```json
{"sucesso":false,"erro":{"codigo":409,"nome":"CategoriaDuplicada","mensagem":"Já existe uma categoria com esse nome para a natureza informada."}}
```

Verifique o status HTTP antes de ler o JSON. Uma solicitação sem sessão pode receber 401 sem corpo. O login bem-sucedido devolve o token diretamente em `accessToken`.

A API usa um titular por instalação. No ambiente Development, configure os segredos uma única vez na pasta api (PowerShell). Guarde o ID estável para continuar acessando os mesmos dados.

```powershell
$chaveTitular = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
dotnet user-secrets set "Titular:Id" ([guid]::NewGuid().ToString()) --project src/API
dotnet user-secrets set "Titular:Chave" $chaveTitular --project src/API
```

Em produção configure Titular__Id e Titular__Chave no ambiente do servidor. Use HTTPS. A chave precisa ter pelo menos 32 caracteres. A sessão fica indisponível sem essa configuração.

Envie POST /api/v1/sessao com JSON contendo o campo chave. Use o accessToken retornado no cabeçalho Authorization: Bearer <token>. Ao expirar, abra outra sessão. O titular vem da sessão.

| Rota sob /api/v1 | Dados |
|---|---|
| GET /categorias | Inclui arquivadas e a versão atual. |
| POST /categorias | {"natureza":"Despesa","nome":"Lazer","descricao":"Cinema"} |
| PATCH /categorias/{id} | {"versao":1,"nome":"Lazer e entretenimento"} ou {"versao":1,"arquivada":true}. |
| PUT /metas/{categoriaId} | {"versao":1,"mensalCentavos":20000}. Zero define uma meta e null remove a meta. Usar a versão da categoria. |
| GET /metas | Histórico por categoria, médias, metas mensais e anuais, orçamento parcial e taxas em fração. |
| POST /lancamentos | {"natureza":"Despesa","categoriaId":"<guid>","data":"2027-01-01","valorCentavos":1000,"contraparte":"Café","observacao":"Lanche"} |
| GET /lancamentos | Filtros inicio, fim, categoriaId, natureza (Renda ou Despesa), busca em contraparte e observação, pagina (1 por padrão) e tamanho (50 por padrão, máximo 200). |
| PATCH /lancamentos/{id} | {"versao":1,"valorCentavos":1200}. Campos de texto aceitam null para limpar. |
| DELETE /lancamentos/{id}?versao=2 | Cancela o lançamento e o exclui das consultas de realizados. |
| GET /relatorios/resumo?inicio=2027-01-01&fim=2027-02-28 | Painel mensal. O parâmetro categoriaDespesaId limita apenas o detalhe da despesa. |
| GET /relatorios/metas?inicio=2027-01-01&fim=2027-02-28 | Compara o realizado com as metas atuais multiplicadas pelos meses civis do intervalo. |
| GET /relatorios/historico?inicio1=2027-02-01&fim1=2027-02-28&inicio2=2027-01-01&fim2=2027-01-31 | Compara o primeiro intervalo com o segundo. |

Para seleção automática, omita as datas e use `periodo=ultimoMes` (padrão), `3meses`, `6meses`, `12meses` ou `ano` (acumulado). Resumo e metas também aceitam `historico`. A comparação histórica mensal aceita `compararCom=mesAnterior` (padrão) ou `anoAnterior`. Os demais períodos usam o ano anterior.

Em `dados`, consulte `resumo`, `base` histórica ou `planejado`, `totais`, `medias`, `categorias` e `serieMensal`. Valores monetários usam centavos, com médias decimais para arredondamento na exibição. Taxas e variações são frações e os campos com sufixo Pp usam pontos percentuais. Valores indisponíveis retornam null. Para abrir os movimentos de uma linha, use GET /lancamentos com categoriaId, inicio e fim do período correspondente.

Envie Idempotency-Key com até 128 caracteres nos POST de categorias e lançamentos. Reenvie a mesma chave e o mesmo corpo para recuperar a resposta original (201). Alterar o conteúdo com a mesma chave retorna 409. A versão recebida após cada gravação deve acompanhar a próxima alteração. Em caso de 409 por versão, consulte o registro atualizado antes de editar novamente.
