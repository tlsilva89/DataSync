# DataSync

Aplicação desktop cross-platform para migração de dados entre bancos de dados relacionais. Permite copiar tabelas inteiras (schema + dados + índices + chaves estrangeiras) entre MySQL, PostgreSQL e SQL Server em três passos simples, com acompanhamento em tempo real via log e barra de progresso.

---

## Funcionalidades

- **Migração entre 9 combinações** — qualquer origem para qualquer destino entre MySQL, PostgreSQL e SQL Server
- **Criação automática do banco de destino** — se o banco não existir, a aplicação o cria antes de iniciar
- **Descoberta automática de schema** — lista todas as tabelas da origem com contagem exata de linhas e tamanho estimado
- **Seleção granular de tabelas** — escolha quais tabelas migrar com seleção individual, "Selecionar Tudo" e "Desmarcar Tudo"
- **Mapeamento de tipos cross-database com precisão preservada** — converte tipos entre dialetos SQL mantendo `VARCHAR(500)`, `DECIMAL(10,2)` etc.
- **Migração de índices, PKs e chaves estrangeiras** — opção para recriar automaticamente no destino toda a estrutura de constraints
- **Dois modos de escrita** — inserir apenas linhas novas (preservando existentes) ou truncar e reinserir tudo
- **Suporte a schemas PostgreSQL customizados** — campo configurável; não limitado ao schema `public`
- **Cancelamento durante a migração** — botão dedicado para interromper o processo de forma segura a qualquer momento
- **Progresso em tempo real** — barra de progresso por tabela, barra geral e log detalhado com níveis (Info, Sucesso, Aviso, Erro)
- **Copiar log para área de transferência** — botão dedicado para copiar toda a log da migração
- **Interface dark mode** — UI moderna com tema escuro baseado em Avalonia e Fluent Design

---

## Tecnologias

| Camada | Tecnologia |
|---|---|
| Runtime | .NET 10 |
| UI | Avalonia 12.0.1 |
| Padrão arquitetural | MVVM |
| MVVM Toolkit | CommunityToolkit.Mvvm 8.4.1 |
| MySQL | MySqlConnector 2.4.0 |
| PostgreSQL | Npgsql 9.0.2 |
| SQL Server | Microsoft.Data.SqlClient 5.2.2 |

---

## Requisitos

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Acesso de rede aos servidores de banco de dados de origem e destino
- Usuário com permissões de leitura na origem e criação de tabelas/inserção no destino

---

## Como executar

```bash
# Clonar o repositório
git clone https://github.com/seu-usuario/DataSync.git
cd DataSync

# Compilar
dotnet build DataSync/DataSync.csproj

# Executar
dotnet run --project DataSync/DataSync.csproj
```

Para gerar um executável standalone:

```bash
# Linux x64
dotnet publish DataSync/DataSync.csproj -c Release -r linux-x64 --self-contained

# Windows x64
dotnet publish DataSync/DataSync.csproj -c Release -r win-x64 --self-contained

# macOS arm64 (Apple Silicon)
dotnet publish DataSync/DataSync.csproj -c Release -r osx-arm64 --self-contained
```

O binário gerado ficará em `DataSync/bin/Release/net10.0/<rid>/publish/`.

---

## Como usar

### Passo 1 — Conexões

Preencha os dados de conexão da **origem** (banco que será lido) e do **destino** (banco que receberá os dados):

- **Tipo de banco**: MySQL, PostgreSQL ou SQL Server
- **Servidor**: endereço IP ou hostname
- **Porta**: preenchida automaticamente conforme o tipo (3306 / 5432 / 1433)
- **Banco de dados** (obrigatório na origem; opcional no destino — se omitido, usa o mesmo nome da origem)
- **Schema** (somente PostgreSQL): schema da origem/destino a ser usado; padrão `public`
- **Usuário** e **Senha**

Clique em **Testar Conexões**. A aplicação valida a origem com o banco especificado e o destino apenas no nível do servidor (não exige que o banco de destino exista). Se as credenciais forem válidas, o schema da origem é carregado automaticamente.

### Passo 2 — Tabelas

Uma lista com todas as tabelas da origem é exibida, com contagem exata de linhas e tamanho estimado. Antes de iniciar, configure as opções de migração:

**Modo de escrita**

| Modo | Comportamento |
|---|---|
| Inserir novos (preservar existentes) | Cria a tabela se não existir e insere apenas linhas novas, sem alterar dados existentes |
| Truncar e reinserir tudo | Cria a tabela se não existir, esvazia-a com `TRUNCATE` e insere todas as linhas da origem |

**Migrar índices, PKs e chaves estrangeiras** — quando marcada, a migração executa três fases:
1. Estrutura e dados de todas as tabelas selecionadas
2. Índices e chaves primárias de cada tabela
3. Chaves estrangeiras de cada tabela (após todas as tabelas existirem no destino)

Marque as tabelas desejadas e clique em **Iniciar Migração**.

### Passo 3 — Migração

O progresso é exibido em tempo real:

- **Barra superior**: progresso geral (% de tabelas concluídas)
- **Barra inferior**: progresso da tabela em migração no momento
- **Log**: cada evento registrado com timestamp e código de cor por nível

O botão **⏹ Cancelar** interrompe o processo de forma segura após a operação atual — nenhuma linha parcialmente inserida é deixada no destino.

Ao finalizar, o botão **Copiar Log** copia todo o histórico para a área de transferência.

---

## Migrações suportadas

| Origem \ Destino | MySQL | PostgreSQL | SQL Server |
|---|:---:|:---:|:---:|
| **MySQL** | ✓ | ✓ | ✓ |
| **PostgreSQL** | ✓ | ✓ | ✓ |
| **SQL Server** | ✓ | ✓ | ✓ |

---

## Mapeamento de tipos de dados

A precisão original é preservada quando disponível (ex.: `VARCHAR(500)` → `VARCHAR(500)`). Os valores da tabela abaixo são os defaults aplicados quando nenhuma precisão é declarada na origem.

| Tipo normalizado | MySQL | PostgreSQL | SQL Server |
|---|---|---|---|
| `int` | `INT` | `INTEGER` | `INT` |
| `bigint` | `BIGINT` | `BIGINT` | `BIGINT` |
| `smallint` | `SMALLINT` | `SMALLINT` | `SMALLINT` |
| `tinyint` | `TINYINT` | `SMALLINT` | `TINYINT` |
| `varchar` | `VARCHAR(255)` | `VARCHAR(255)` | `NVARCHAR(255)` |
| `char` | `CHAR(1)` | `CHAR(1)` | `NCHAR(1)` |
| `text` | `LONGTEXT` | `TEXT` | `NVARCHAR(MAX)` |
| `decimal` | `DECIMAL(18,6)` | `NUMERIC(18,6)` | `DECIMAL(18,6)` |
| `float` | `FLOAT` | `REAL` | `REAL` |
| `double` | `DOUBLE` | `DOUBLE PRECISION` | `FLOAT` |
| `datetime` | `DATETIME` | `TIMESTAMP` | `DATETIME2` |
| `date` | `DATE` | `DATE` | `DATE` |
| `time` | `TIME` | `TIME` | `TIME` |
| `boolean` | `TINYINT(1)` | `BOOLEAN` | `BIT` |
| `blob` | `LONGBLOB` | `BYTEA` | `VARBINARY(MAX)` |
| `json` | `JSON` | `JSONB` | `NVARCHAR(MAX)` |
| `uuid` | `VARCHAR(36)` | `UUID` | `UNIQUEIDENTIFIER` |

Tipos não reconhecidos são mapeados para o equivalente de texto máximo no banco de destino.

---

## Arquitetura

```
DataSync/
├── Core/
│   ├── Models/
│   │   ├── ConnectionConfig.cs      # Configuração de conexão + connection strings
│   │   ├── TableInfo.cs             # Metadados de tabela (nome, linhas, tamanho)
│   │   ├── MigrationProgress.cs     # Progresso e níveis de log
│   │   ├── LogEntry.cs              # Entrada de log com timestamp formatado
│   │   ├── MigrationMode.cs         # Enum: InsertNew | TruncateFirst
│   │   ├── IndexInfo.cs             # Metadados de índice (nome, colunas, único, PK)
│   │   └── ForeignKeyInfo.cs        # Metadados de FK (colunas, tabela referenciada, regras)
│   └── Services/
│       ├── IDatabaseMigrator.cs     # Interface pública de orquestração
│       ├── IDatabaseProvider.cs     # Interface interna por banco de dados
│       ├── MigrationEngine.cs       # Orquestrador: coordena leitura, escrita e progresso
│       ├── MigratorFactory.cs       # Factory: resolve o provider pelo DbType
│       ├── DbTypeMapper.cs          # Mapeamento cross-database de tipos (com precisão)
│       ├── MySqlProvider.cs         # Provider MySQL (INSERT em lotes de 200 linhas)
│       ├── PostgresProvider.cs      # Provider PostgreSQL (COPY BINARY via Npgsql)
│       └── SqlServerProvider.cs     # Provider SQL Server (SqlBulkCopy)
├── ViewModels/
│   ├── ViewModelBase.cs             # Base MVVM
│   ├── ConnectionViewModel.cs       # Estado do formulário de conexão (inclui Schema)
│   └── MainWindowViewModel.cs       # Fluxo completo dos 3 passos + cancelamento
├── Views/
│   ├── MainWindow.axaml             # UI declarativa XAML (3 passos em um único Window)
│   └── MainWindow.axaml.cs         # Code-behind: scroll automático + cópia de log
├── Converters/
│   └── LogLevelToBrushConverter.cs # Converte LogLevel em cor para o log visual
├── App.axaml                        # Estilos globais, tema dark, paleta de cores
└── ViewLocator.cs                   # Resolução automática de View por ViewModel
```

### Fluxo de migração

```
MainWindowViewModel.RunMigrationAsync
    │
    ├─ CreateDatabaseIfNotExistsAsync()   → cria o banco de destino se necessário
    │
    ├─ FASE 1 — Dados (para cada tabela selecionada)
    │   ├─ MigrationEngine.MigrateTableAsync(mode)
    │   │   ├─ src.GetTableSchemaAsync()           → lê colunas e tipos
    │   │   ├─ src.GetTableRowCountAsync()          → SELECT COUNT(*) para progresso
    │   │   ├─ dst.CreateTableIfNotExistsAsync()    → cria tabela com tipos mapeados
    │   │   ├─ dst.TruncateTableAsync()             → (apenas no modo TruncateFirst)
    │   │   └─ dst.BulkWriteAllAsync(
    │   │          src.ReadTableBatchesAsync()      → lotes de 5.000 linhas
    │   │      )
    │   │          ├─ MySQL      → INSERT IGNORE em chunks de 200 (parâmetros nomeados)
    │   │          ├─ PostgreSQL → COPY BINARY via BeginBinaryImportAsync
    │   │          └─ SQL Server → SqlBulkCopy em lotes de 5.000 linhas
    │   └─ (cancela se CancellationToken acionado)
    │
    ├─ FASE 2 — Índices e PKs (quando "Migrar índices" ativado)
    │   └─ MigrationEngine.MigrateIndexesAsync (para cada tabela)
    │       ├─ src.GetIndexesAsync()               → lê índices e PKs da origem
    │       └─ dst.CreateIndexesAsync()            → ALTER TABLE ADD PRIMARY KEY /
    │                                                 CREATE [UNIQUE] INDEX
    │
    └─ FASE 3 — Chaves estrangeiras (após todas as tabelas existirem)
        └─ MigrationEngine.MigrateForeignKeysAsync (para cada tabela)
            ├─ src.GetForeignKeysAsync()           → lê FKs com regras ON DELETE/UPDATE
            └─ dst.CreateForeignKeysAsync()        → ALTER TABLE ADD CONSTRAINT FOREIGN KEY
```

---

## Licença

MIT
