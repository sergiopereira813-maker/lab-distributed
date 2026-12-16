## 0. Decisão fundacional

| Fonte de verdade | Ordem resultante |
|---|---|
| **Banco (database first)** | Banco → Data (scaffold) → Contracts → API → Broker → Worker → Deploy → CI/CD → Testes |
| **Contrato/Evento (event first)** | Contracts → API → Broker → Worker → Data → Deploy → CI/CD → Testes |
| **API (code first)** | API → Data → Contracts → Broker → Worker → Deploy → CI/CD → Testes |

**No seu lab:** database first com outbox transacional.
O banco é a verdade; `Lab.Contracts` é derivado das entidades; o outbox é padrão de publicação, não fonte de verdade.

---

## 1. Banco (modelagem relacional)

**O que é:** o schema — tabelas, PK, FK, índices, constraints. É a fonte de verdade.

**O que fazer:**
- Modelar `Pedidos` (PK `PedidoId`, `Cliente`, `Valor`, `CriadoEm`, `Status`).
- Modelar `OutboxMessages` (PK `Id`, `Tipo`, `Payload`, `CriadoEm`, `ProcessadoEm`).
- Índice em `OutboxMessages(ProcessadoEm, CriadoEm)` para o polling.
- Definir se `Status` é enum/string e as constraints.

**Critério de aceite:** o schema aplica no SQL Server; as queries de polling e de idempotência usam índice.

---

## 2. Data (`Lab.Data` — database first com alterações posteriores)

**O que é:** `DbContext` + entidades geradas por scaffolding a partir do banco, com alterações posteriores (mão/migration).

**Bootstrap de runtime (não confundir com code first):**
- `EnsureCreatedAsync` no worker é uma chamada de runtime que garante que o banco existe antes de operar.
- Se o banco já existe: no-op. Se não existe (volume novo): cria a partir do modelo atual do `DbContext`.
- Isso é conveniência de lab/deploy, **não** define code first vs database first.

**Critério de aceite:** `dotnet build` compila; `DbContext` conecta; o schema do banco bate com o modelo (sem drift).

---

## 3. Contracts (`Lab.Contracts` — derivado)

**O que é:** records que atravessam fronteiras (API ↔ broker ↔ worker). São **projeções** das entidades, não a fonte de verdade.

**O que fazer:**
- `PedidoCriado` com os campos que o broker carrega (subconjunto da entidade `Pedido`).
- `PedidoProcessado` idem.
- Mapear entidade → contrato no service (não usar entidade como contrato).

**Critério de aceite:** contratos compilam isolados; o mapeamento entidade→contrato é explícito.

**Armadilha:** colocar a entidade scaffolded no contrato. Entidade é `class` com navegação; contrato é `record` plano.

---

## 4. API (`Lab.Api`)

(igual ao mapa anterior: endpoint → service → transação com entidade + outbox)

## 5. Broker (topologia)

(igual: worker declara DLX/DLQ/fila)

## 6. Worker (`Lab.Worker`)

(igual: OutboxPublisher + polling + consumer + idempotência)

## 7. Deploy

(igual: compose com healthchecks)

## 8. CI/CD

(igual: build + test + push GHCR)

## 9. Testes

(igual: contratos, outbox, publisher, consumer; mocks; integração depois)

---

## Aplicado ao seu lab (`lab-distributed`) — corrigido

| Etapa | Estado | Observação |
|---|---|---|
| 0. Fonte de verdade | **Database first + outbox** | Banco é a verdade; outbox é padrão de publicação |
| 1. Banco | Concluído | Schema com `Pedidos` e `OutboxMessages` |
| 2. Data | Concluído | `LabDbContext` + entidades scaffolded |
| 3. Contracts | Concluído | `PedidoCriado`, `PedidoProcessado` derivados |
| 4. API | Concluído | `POST /pedidos` → `PedidoService` → outbox |
| 5. Broker topologia | Concluído | Worker declara DLX/DLQ/fila |
| 6. Worker | Concluído | `OutboxPublisher` + polling + consumer |
| 7. Deploy | Concluído | `deploy/docker-compose.yml` |
| 8. CI/CD | **Em andamento** | `Lab.Tests` vazio; `ci.yml` não existe |
| 9. Testes | **Próximo** | 4 testes de `PedidoCriado` |