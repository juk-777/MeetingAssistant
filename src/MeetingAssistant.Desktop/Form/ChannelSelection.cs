using MeetingAssistant.Infrastructure.Audio;

namespace MeetingAssistant.Desktop.Form;

/// <summary>
/// Пункт списка устройств канала.
/// </summary>
/// <param name="Id">ID устройства; <see langword="null"/> — устройство ОС по умолчанию на момент старта.</param>
/// <param name="Name">Имя устройства без пометок: оно запоминается.</param>
/// <param name="Label">Подпись пункта.</param>
internal sealed record DeviceOption(string? Id, string Name, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Список устройств одного канала и что в нём выбрано при открытии окна.
/// </summary>
/// <param name="Options">Первый пункт — «По умолчанию», дальше активные устройства.</param>
/// <param name="Selected">Выбранный пункт.</param>
/// <param name="Missing">Запомненное устройство, которого нет среди активных: строка под списком.</param>
internal sealed record ChannelSelection(IReadOnlyList<DeviceOption> Options, DeviceOption Selected, string? Missing)
{
    /// <summary>
    /// Пункты из активных устройств; выбрано запомненное, если оно среди них, иначе «По умолчанию».
    /// </summary>
    public static ChannelSelection Build(IReadOnlyList<AudioDevice> devices, RememberedDevice? remembered)
    {
        AudioDevice? current = devices.FirstOrDefault(device => device.IsDefault);
        var byDefault = new DeviceOption(
            null,
            string.Empty,
            current is null ? "По умолчанию" : $"По умолчанию (сейчас: {current.Name})");
        List<DeviceOption> options = [byDefault, .. devices.Select(device => new DeviceOption(device.Id, device.Name, Label(device)))];

        if (remembered is null)
        {
            return new ChannelSelection(options, byDefault, null);
        }

        DeviceOption? found = options.FirstOrDefault(option => option.Id == remembered.Id);
        return found is null
            ? new ChannelSelection(options, byDefault, $"Запомненное устройство «{remembered.Name}» не найдено.")
            : new ChannelSelection(options, found, null);
    }

    /// <summary>
    /// Что запомнить: «По умолчанию» запоминается как отсутствие выбора, а не как ID текущего устройства.
    /// </summary>
    public static RememberedDevice? Remember(DeviceOption option) =>
        option.Id is null ? null : new RememberedDevice(option.Id, option.Name);

    private static string Label(AudioDevice device)
    {
        List<string> marks = [];

        if (device.IsDefault)
        {
            marks.Add("по умолчанию");
        }

        if (device.IsCommunicationsDefault)
        {
            marks.Add("связь по умолчанию");
        }

        return marks.Count == 0 ? device.Name : $"{device.Name} ({string.Join(", ", marks)})";
    }
}
