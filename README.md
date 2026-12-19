# Bot de WhatsApp — Triagem de Leads de Advocacia Imobiliária ⚖️💬

Bot de primeiro atendimento no WhatsApp para escritório de **advocacia imobiliária**,
feito em **C# / .NET 8** (ASP.NET Core Minimal API), usando a **WhatsApp Cloud API
oficial da Meta** — nada de biblioteca não oficial que derruba número.

Ele recebe o cliente, apresenta os **tipos de caso**, coleta **nome**, pede
**consentimento LGPD** para registrar os dados, coleta uma **breve descrição** e a
**urgência**, registra o lead e oferece **falar com a advogada** (handoff: o bot para
de responder e o caso fica marcado como aguardando atendimento).

O fluxo inteiro é **configurável pelo arquivo [`fluxo.json`](fluxo.json)**, sem recompilar.
A persistência principal é **PostgreSQL via EF Core (Npgsql)**; sem connection string
configurada, o bot roda com **fallback em arquivo JSON local**, para testar sem banco.

> Projeto de exemplo/portfólio e base para uso real em escritório pequeno.
> O bot faz **triagem**, não dá parecer jurídico: as respostas deixam claro que a
> advogada avalia o caso.

## Como a conversa funciona

```
Cliente manda "oi"
  └─ Bot: boas-vindas (sem pedir documentos/dados sensíveis) + menu
       1) Compra/venda de imóvel   2) Contrato de locação
       3) Despejo/inadimplência    4) Regularização de imóvel
       5) Questão de condomínio    6) Falar com a advogada
Cliente escolhe o tipo de caso (tocando ou digitando o número)
  └─ Bot: "Qual é o seu nome completo?"
  └─ Bot: consentimento LGPD  [Sim, pode registrar] [Não, prefiro não]
       ├─ Não → nada é registrado; pode falar direto com a advogada ou voltar
       └─ Sim → "Descreva brevemente o caso..." (ou "prefiro explicar depois")
             → urgência: [Urgente: tenho prazo] [Preciso esta semana] [Sem urgência]
             → lead registrado + resposta automática (sem parecer jurídico)
             → [Falar com a advogada] [Voltar ao menu]
                  └─ Advogada → status "aguardando-atendimento", bot silencia
```

Detalhes do comportamento:

- Aceita a opção pelo **clique** (botão/lista), pelo **número digitado** (`3`) ou por
  **parte do título** (`despejo`, sem se importar com acento).
- Digitar **`menu`** a qualquer momento volta ao menu principal.
- Um **lead por telefone**: se o cliente voltar, o registro é atualizado.
- A descrição é guardada como **resumo curto** (máx. 500 caracteres). O bot pede
  explicitamente para **não enviar documentos, CPF, senhas ou dados bancários**.
- Editar o `fluxo.json` com o bot rodando **recarrega sozinho** (se o JSON ficar
  inválido, ele mantém o fluxo anterior e avisa no log).
- Áudio/imagem: o bot pede para a pessoa escrever em texto.

## Arquitetura

```
WhatsApp do cliente
      │  mensagem
      ▼
Meta (Cloud API) ──POST /webhook──► Program.cs (Minimal API)
                                        │
                                        ▼
                                  MotorConversa  ◄── fluxo.json (casos/textos)
                                  (máquina de estados)
                                        │
                    ┌───────────────────┴───────────────────┐
                    ▼                                       ▼
            IRepositorioLeads                       ClienteWhatsApp
            ├─ PostgreSQL (EF Core/Npgsql)          Graph API (resposta)
            └─ data/leads.json (fallback)

POST /simular ──► MotorConversa (mesmo motor, sem WhatsApp) ──► JSON
GET  /leads   ──► lista os leads (cabeçalho X-Chave-Api)
```

| Arquivo | Papel |
|---|---|
| `Program.cs` | Endpoints e escolha da persistência (PostgreSQL x JSON) |
| `Servicos/MotorConversa.cs` | Máquina de estados da triagem (não conhece HTTP/WhatsApp) |
| `Servicos/ClienteWhatsApp.cs` | Envia texto/botões/lista pela Graph API |
| `Servicos/InterpretadorWebhook.cs` | Extrai mensagens do payload da Meta |
| `Servicos/ValidadorAssinaturaMeta.cs` | Valida o `X-Hub-Signature-256` (se houver App Secret) |
| `Dados/BotDbContext.cs` | EF Core: tabela `Leads`, índice único por telefone |
| `Servicos/RepositorioLeadsBanco.cs` | Persistência em PostgreSQL |
| `Servicos/RepositorioLeads.cs` | Interface + fallback em `data/leads.json` |
| `Servicos/CarregadorFluxo.cs` | Lê o `fluxo.json` e recarrega quando ele muda |
| `fluxo.json` | **Personalização do escritório**: textos, casos e urgências |

Único pacote NuGet: `Npgsql.EntityFrameworkCore.PostgreSQL`. O resto é BCL.

## Como rodar (sem banco, para testar)

Pré-requisito: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
cd bot-wpp-leads
dotnet run
```

Sobe em `http://localhost:5080`, usando `data/leads.json`. Abra a URL no navegador
para ver o status (inclusive qual persistência está ativa).

## Como testar sem WhatsApp (simulador)

`POST /simular` roda a **mesma conversa** e devolve as respostas em JSON.
Use sempre o **mesmo telefone** para continuar a conversa.

**Linux/macOS (bash):**

```bash
BASE=http://localhost:5080/simular
CT="Content-Type: application/json"

# 1) Cliente chega -> boas-vindas + menu de casos
curl -s -X POST $BASE -H "$CT" -d '{"telefone":"5531999999999","texto":"oi"}'

# 2) Escolhe o tipo de caso (3 = despejo/inadimplência)
curl -s -X POST $BASE -H "$CT" -d '{"telefone":"5531999999999","texto":"3"}'

# 3) Nome
curl -s -X POST $BASE -H "$CT" -d '{"telefone":"5531999999999","texto":"Maria Silva"}'

# 4) Consentimento LGPD
curl -s -X POST $BASE -H "$CT" -d '{"telefone":"5531999999999","texto":"sim"}'

# 5) Breve descrição (sem documentos/dados sensíveis)
curl -s -X POST $BASE -H "$CT" -d '{"telefone":"5531999999999","texto":"Inquilino com 3 meses de aluguel atrasado e nao responde."}'

# 6) Urgência -> lead registrado + resposta automática
curl -s -X POST $BASE -H "$CT" -d '{"telefone":"5531999999999","texto":"urgente"}'

# 7) Pede a advogada (handoff) — depois disso o bot silencia para esse número
curl -s -X POST $BASE -H "$CT" -d '{"telefone":"5531999999999","texto":"humano"}'
```

**Windows (PowerShell):** use `curl.exe` com aspas simples por fora, um comando por vez:

```powershell
curl.exe -s -X POST http://localhost:5080/simular -H "Content-Type: application/json" -d '{"telefone":"5531999999999","texto":"oi"}'
```

Ver os leads (chave padrão do `appsettings.json`; troque em produção):

```bash
curl -s http://localhost:5080/leads -H "X-Chave-Api: troque-esta-chave"
# fila da advogada:
curl -s "http://localhost:5080/leads?status=aguardando-atendimento" -H "X-Chave-Api: troque-esta-chave"
```

Exemplo de lead registrado:

```json
{
  "nome": "Maria Silva",
  "telefone": "5531999999999",
  "opcaoId": "despejo-inadimplencia",
  "opcaoTitulo": "Despejo/inadimplência",
  "descricaoCaso": "Inquilino com 3 meses de aluguel atrasado e nao responde.",
  "urgencia": "Urgente: tenho prazo",
  "consentimentoLgpd": true,
  "consentimentoEm": "2026-12-19T11:30:00-03:00",
  "status": "aguardando-atendimento"
}
```

## Banco de dados: PostgreSQL gratuito (Neon ou Supabase)

Com a variável `ConnectionStrings__Padrao` definida, o bot usa PostgreSQL e cria a
tabela `Leads` na primeira subida (`EnsureCreated`). Sem ela, usa o JSON local.

> ⚠️ Planos gratuitos mudam com frequência. Os limites abaixo são qualitativos de
> propósito: **confirme armazenamento, computação, pausa por inatividade e região na
> página do provedor antes de decidir**. Para o volume de um escritório pequeno
> (dezenas/centenas de leads), qualquer um dos dois tende a bastar no início.

### Opção A — Neon

1. Crie conta em [neon.tech](https://neon.tech) e um projeto (escolha a região mais
   próxima do Brasil disponível no plano).
2. No painel do projeto, copie os dados de conexão (host, banco, usuário e senha).
   O Neon trabalha com **SSL obrigatório** e pode **pausar a computação por
   inatividade** no plano gratuito, acordando na próxima conexão (a primeira
   requisição depois da pausa pode demorar um pouco).
3. Monte a connection string no formato do Npgsql (abaixo) e defina a variável.

### Opção B — Supabase

1. Crie conta em [supabase.com](https://supabase.com) e um projeto (defina a senha
   do banco na criação e guarde-a).
2. Em **Project Settings → Database**, pegue host, porta, banco e usuário da conexão
   direta (ou do pooler, se for usar muitas instâncias).
3. Projetos gratuitos podem **pausar após período sem uso** e têm limites de
   armazenamento/computação — confirme as regras atuais no painel.
4. Monte a connection string e defina a variável.

### Connection string (formato Npgsql)

```
Host=SEU-HOST;Port=5432;Database=SEU-BANCO;Username=SEU-USUARIO;Password=SUA-SENHA;SSL Mode=Require;Trust Server Certificate=true
```

Defina por variável de ambiente (nunca commite a string real):

**bash:**

```bash
export ConnectionStrings__Padrao="Host=...;Port=5432;Database=...;Username=...;Password=...;SSL Mode=Require;Trust Server Certificate=true"
dotnet run
```

**PowerShell:**

```powershell
$env:ConnectionStrings__Padrao = "Host=...;Port=5432;Database=...;Username=...;Password=...;SSL Mode=Require;Trust Server Certificate=true"
dotnet run
```

Na subida, o log mostra `Persistência: PostgreSQL (EF Core/Npgsql)` e a tabela
`Leads` é criada se não existir. A URL `/` também informa a persistência ativa.

### EnsureCreated x Migrations

Hoje o projeto usa `Database.EnsureCreatedAsync()` no `Program.cs`: simples e
suficiente para começar, mas **não evolui o schema** depois que a tabela existe.
Quando o modelo começar a mudar, migre para migrations do EF Core:

```bash
dotnet tool install --global dotnet-ef
dotnet add package Microsoft.EntityFrameworkCore.Design
dotnet ef migrations add Inicial
dotnet ef database update
```

E troque `EnsureCreatedAsync()` por `MigrateAsync()` no `Program.cs`
(não misture os dois no mesmo banco).

### Alternativas

- **SQLite**: arquivo local, zero servidor; bom para uma única instância com disco
  persistente. Troque o pacote para `Microsoft.EntityFrameworkCore.Sqlite` e
  `UseNpgsql` por `UseSqlite`.
- **SQL Server**: também funciona com EF Core (`Microsoft.EntityFrameworkCore.SqlServer`
  + `UseSqlServer`), se um dia fizer sentido; a interface e os comandos são os mesmos.

## Como conectar no WhatsApp de verdade (Cloud API)

### 1. Criar o app na Meta

1. Acesse [Meta for Developers](https://developers.facebook.com/apps/) e crie um app
   do tipo **Empresa (Business)**.
2. Adicione o produto **WhatsApp**.
3. Em **WhatsApp → Configuração da API**, a Meta fornece um **número de teste**, um
   **token temporário** (24h) e o **Phone Number ID**.
4. Cadastre seu celular como **destinatário de teste**.

### 2. Configurar as variáveis de ambiente

**bash:**

```bash
export WhatsApp__TokenAcesso="EAAG...token-da-meta..."
export WhatsApp__IdNumeroTelefone="123456789012345"
export WhatsApp__TokenVerificacao="um-token-que-voce-inventa"
export WhatsApp__SegredoApp="app-secret-do-painel-da-meta"   # opcional, recomendado
export Admin__ChaveApi="uma-chave-forte-para-o-endpoint-leads"
export ConnectionStrings__Padrao="Host=...;Port=5432;Database=...;Username=...;Password=...;SSL Mode=Require;Trust Server Certificate=true"
dotnet run
```

**PowerShell:** mesmo esquema com `$env:NOME = "valor"` para cada variável.

| Variável | O que é |
|---|---|
| `ConnectionStrings__Padrao` | PostgreSQL (vazia/ausente = fallback JSON) |
| `WhatsApp__TokenAcesso` | Token da Graph API (temporário no teste; permanente via usuário do sistema) |
| `WhatsApp__IdNumeroTelefone` | **Phone Number ID** do painel (não é o número de telefone) |
| `WhatsApp__TokenVerificacao` | Token que você inventa e repete no painel do webhook |
| `WhatsApp__SegredoApp` | App Secret. Se definido, o webhook exige assinatura válida |
| `Admin__ChaveApi` | Chave do `GET /leads` |

### 3. Expor o webhook com HTTPS

A Meta só chama URL pública com HTTPS. Para testar da sua máquina, use um túnel:

```bash
ngrok http 5080
# ou: cloudflared tunnel --url http://localhost:5080
```

Em produção, hospede a API (VPS, Azure, Railway, Render...) atrás de HTTPS.

### 4. Cadastrar o webhook no painel da Meta

1. **WhatsApp → Configuração → Webhook → Editar**.
2. **URL:** `https://SUA-URL/webhook`
3. **Token de verificação:** o mesmo de `WhatsApp__TokenVerificacao`.
4. **Verificar e salvar** (a Meta chama o `GET /webhook` deste projeto).
5. Em **Campos do webhook**, assine **`messages`**.

Mande um "oi" do seu celular para o número de teste e o bot responde. 🎉

### 5. Para produção

- **Token permanente:** usuário do sistema no Gerenciador de Negócios, token sem
  expiração com `whatsapp_business_messaging` e `whatsapp_business_management`.
- **Número próprio** verificado (não pode estar ativo no app comum ao mesmo tempo).
- **Janela de 24h:** resposta livre até 24h após a última mensagem do cliente;
  fora dela, só **templates** aprovados.
- **Custos:** a Meta cobra por conversa conforme a categoria; confira a tabela atual.

## Como personalizar o fluxo

Edite o [`fluxo.json`](fluxo.json) — sem recompilar nem reiniciar:

- `nomeNegocio`: troque pelo nome do escritório/advogada.
- `opcoes`: tipos de caso (1–3 viram botões; 4–10 viram lista). Título de botão até
  20 caracteres, item de lista até 24, descrição até 72 (o código corta o excesso).
- `opcoesUrgencia`: níveis de urgência (o padrão usa 3 botões).
- Textos aceitam `{nome}`, `{negocio}` e `{opcao}`.
- Opção com `"falarComHumano": true` transfere após a triagem, sem `resposta`.
- Mantenha as respostas **sem parecer jurídico**: triagem e próximos passos, nunca
  conclusão sobre o caso concreto.

## LGPD e sigilo profissional

- O bot só registra dados **com consentimento explícito** na conversa, e guarda o
  mínimo: nome, telefone, tipo de caso, resumo curto, urgência e o registro do
  consentimento com data/hora. **Não** recebe nem guarda documentos.
- Sem consentimento, **nada é persistido** (nome e conversa ficam só na sessão em
  memória e somem ao reiniciar o serviço).
- Logs não registram nome, descrição do caso nem o corpo do webhook.
- `data/leads.json` está no `.gitignore`; connection string e tokens só por
  variável de ambiente. Restrinja quem acessa o banco e o `GET /leads`, faça backup
  e apague leads que não forem mais necessários.
- A conversa em si também fica nos sistemas da Meta/WhatsApp; oriente o cliente a
  não enviar documentos sensíveis até a advogada pedir pelo canal adequado.

## Próximos passos sugeridos

1. **Aviso à advogada** (e-mail/Telegram/WhatsApp) quando entrar caso urgente ou
   alguém pedir atendimento.
2. **Painel simples** de leads por status/urgência, com botão "assumir atendimento".
3. **Migrations** do EF Core quando o modelo começar a evoluir (acima).
4. **Fila no webhook** (responder 200 na hora e processar depois) para volume maior
   e para não duplicar em reenvios da Meta.
5. **Templates** aprovados para retomar conversa fora da janela de 24h.
6. **Testes automatizados** do `MotorConversa` (ele é puro, fácil de testar).

## Cuidados

- **Nunca** commite token, App Secret, chave de admin ou connection string.
- Use só a **API oficial**: automações não oficiais podem banir o número.
- Este bot é triagem comercial/administrativa; a análise jurídica é sempre da advogada.
