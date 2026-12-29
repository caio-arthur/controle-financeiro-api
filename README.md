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
