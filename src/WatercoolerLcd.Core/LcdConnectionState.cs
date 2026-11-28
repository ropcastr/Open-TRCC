namespace WatercoolerLcd.Core;

/// <summary>
/// Representa o estado explícito do ciclo de vida da conexão de hardware do display LCD.
/// </summary>
public enum LcdConnectionState
{
    /// <summary>Nenhum display compatível encontrado ou driver parado.</summary>
    Disconnected = 0,

    /// <summary>Dispositivo físico ou ponte enumerada, antes da validação do protocolo.</summary>
    DeviceDetected = 1,

    /// <summary>Handshake binário validado com sucesso (ex.: resposta DA DB DC DD em 0416:5302).</summary>
    HandshakeVerified = 2,

    /// <summary>
    /// Dispositivo detectado, mas variante/combinação de saída não suportada para streaming seguro
    /// (ex.: pm/sub desconhecido em 0416:5302 ou dongle 0418:5304 sem monitor secundário 2560x720 ativo).
    /// Nenhum pacote especulativo é enviado ao barramento USB.
    /// </summary>
    UnsupportedVariant = 3,

    /// <summary>Transporte validado e pronto para envio de frames.</summary>
    TransportReady = 4,

    /// <summary>Streaming ativo de frames para o display.</summary>
    Streaming = 5,

    /// <summary>Falha de I/O ou desconexão inesperada durante a sessão.</summary>
    Faulted = 6,
}
