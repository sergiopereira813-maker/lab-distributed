-- V001__agente_schema.sql
-- Domínio de agentes (Database First). Idempotente.
-- Schema: agente

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'agente')
    EXEC('CREATE SCHEMA agente');
GO

IF OBJECT_ID('agente.Cliente', 'U') IS NULL
BEGIN
    CREATE TABLE agente.Cliente (
        ClienteId   UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        Nome        NVARCHAR(200)    NOT NULL,
        CriadoEm    DATETIMEOFFSET   NOT NULL DEFAULT SYSDATETIMEOFFSET()
    );
END
GO

IF OBJECT_ID('agente.Pedidos', 'U') IS NULL
BEGIN
    CREATE TABLE agente.Pedidos (
        PedidoId    UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        Cliente     NVARCHAR(200)    NOT NULL,
        Valor       DECIMAL(18, 2)   NOT NULL,
        Status      NVARCHAR(50)     NOT NULL DEFAULT 'Criado',
        CriadoEm    DATETIMEOFFSET   NOT NULL DEFAULT SYSDATETIMEOFFSET()
    );
END

IF OBJECT_ID('agente.Tarefa', 'U') IS NULL
BEGIN
    CREATE TABLE agente.Tarefa (
        TarefaId    UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        ClienteId   UNIQUEIDENTIFIER NOT NULL,
        Tipo        VARCHAR(30)      NOT NULL,
        Status      VARCHAR(30)      NOT NULL DEFAULT 'pendente',
        CriadoEm    DATETIMEOFFSET   NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        ConcluidoEm DATETIMEOFFSET   NULL,
        CONSTRAINT FK_Tarefa_Cliente FOREIGN KEY (ClienteId)
            REFERENCES agente.Cliente (ClienteId),
        CONSTRAINT CK_Tarefa_Tipo CHECK (Tipo IN ('responder_pergunta', 'gerar_pdf')),
        CONSTRAINT CK_Tarefa_Status CHECK (Status IN ('pendente', 'em_andamento', 'ok', 'falhou'))
    );
    CREATE INDEX IX_Tarefa_ClienteId ON agente.Tarefa (ClienteId);
    CREATE INDEX IX_Tarefa_Status ON agente.Tarefa (Status);
END
GO

IF OBJECT_ID('agente.Pergunta', 'U') IS NULL
BEGIN
    CREATE TABLE agente.Pergunta (
        PerguntaId  UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        TarefaId    UNIQUEIDENTIFIER NOT NULL,
        Texto       NVARCHAR(MAX)    NOT NULL,
        CriadoEm    DATETIMEOFFSET   NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT FK_Pergunta_Tarefa FOREIGN KEY (TarefaId)
            REFERENCES agente.Tarefa (TarefaId)
    );
    CREATE INDEX IX_Pergunta_TarefaId ON agente.Pergunta (TarefaId);
END
GO

IF OBJECT_ID('agente.Resposta', 'U') IS NULL
BEGIN
    CREATE TABLE agente.Resposta (
        RespostaId  UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        PerguntaId  UNIQUEIDENTIFIER NOT NULL,
        Texto       NVARCHAR(MAX)    NOT NULL,
        CriadoEm    DATETIMEOFFSET   NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT FK_Resposta_Pergunta FOREIGN KEY (PerguntaId)
            REFERENCES agente.Pergunta (PerguntaId),
        CONSTRAINT UQ_Resposta_Pergunta UNIQUE (PerguntaId)
    );
END
GO

IF OBJECT_ID('agente.ExecucaoIA', 'U') IS NULL
BEGIN
    CREATE TABLE agente.ExecucaoIA (
        ExecucaoIAId UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        TarefaId     UNIQUEIDENTIFIER NOT NULL,
        Modelo       NVARCHAR(100)    NOT NULL,
        Prompt       NVARCHAR(MAX)    NOT NULL,
        TokensEntrada INT             NULL,
        TokensSaida   INT             NULL,
        LatenciaMs    INT             NULL,
        Confianca     DECIMAL(5,4)    NULL,
        CriadoEm      DATETIMEOFFSET  NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT FK_ExecucaoIA_Tarefa FOREIGN KEY (TarefaId)
            REFERENCES agente.Tarefa (TarefaId)
    );
    CREATE INDEX IX_ExecucaoIA_TarefaId ON agente.ExecucaoIA (TarefaId);
END
GO

IF OBJECT_ID('agente.Artefato', 'U') IS NULL
BEGIN
    CREATE TABLE agente.Artefato (
        ArtefatoId  UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
        TarefaId    UNIQUEIDENTIFIER NOT NULL,
        Caminho     NVARCHAR(500)    NOT NULL,
        Hash        NVARCHAR(64)     NULL,
        Status      VARCHAR(30)      NOT NULL DEFAULT 'pendente',
        CriadoEm    DATETIMEOFFSET   NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT FK_Artefato_Tarefa FOREIGN KEY (TarefaId)
            REFERENCES agente.Tarefa (TarefaId),
        CONSTRAINT CK_Artefato_Status CHECK (Status IN ('pendente', 'ok', 'falhou'))
    );
    CREATE INDEX IX_Artefato_TarefaId ON agente.Artefato (TarefaId);
END
GO

IF NOT EXISTS (SELECT 1 FROM agente.Cliente WHERE ClienteId = '11111111-1111-1111-1111-111111111111')
BEGIN
    INSERT INTO agente.Cliente (ClienteId, Nome)
    VALUES ('11111111-1111-1111-1111-111111111111', 'Cliente Seed');

    INSERT INTO agente.Tarefa (TarefaId, ClienteId, Tipo, Status)
    VALUES ('22222222-2222-2222-2222-222222222222',
            '11111111-1111-1111-1111-111111111111',
            'responder_pergunta', 'ok');

    INSERT INTO agente.Pergunta (PerguntaId, TarefaId, Texto)
    VALUES ('33333333-3333-3333-3333-333333333333',
            '22222222-2222-2222-2222-222222222222',
            'Qual é a capital da França?');

    INSERT INTO agente.Resposta (RespostaId, PerguntaId, Texto)
    VALUES ('44444444-4444-4444-4444-444444444444',
            '33333333-3333-3333-3333-333333333333',
            'Paris.');
END
GO