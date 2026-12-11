namespace PsTerminal.Protocol;

/// <summary>
/// Типи повідомлень протоколу клієнт-сервер.
/// Кадр на дроті: [1 байт тип][4 байти довжина (LE)][дані].
/// </summary>
public enum MessageType : byte
{
    /// <summary>Клієнт → сервер: створити сесію (JSON <see cref="SessionRequest"/>).</summary>
    CreateSession = 1,
    /// <summary>Сервер → клієнт: сесію створено (JSON <see cref="SessionInfo"/>).</summary>
    SessionCreated = 2,
    /// <summary>Клієнт → сервер: введення з клавіатури (сирі байти UTF-8 / VT).</summary>
    Input = 3,
    /// <summary>Клієнт → сервер: зміна розміру (2 × int32: стовпці, рядки).</summary>
    Resize = 4,
    /// <summary>Сервер → клієнт: вивід процесу (сирі байти UTF-8 / VT).</summary>
    Output = 5,
    /// <summary>Сервер → клієнт: процес завершився (int32 код виходу).</summary>
    Exited = 6,
    /// <summary>Сервер → клієнт: помилка (UTF-8 текст).</summary>
    Error = 7,
    /// <summary>Клієнт → сервер: закрити сесію.</summary>
    Close = 8,
}
