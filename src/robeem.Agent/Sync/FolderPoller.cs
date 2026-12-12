using Microsoft.Extensions.Options;
using robeem.Agent.Cloud;
using robeem.Agent.Storage;
using robeem.Contracts.Attendance.Agent;

namespace robeem.Agent.Sync;

/// <summary>
/// Watches the folders the server assigned to this agent (the devices whose driver is <see cref="AgentProtocol.FolderDriver"/>; the
/// device's address is the folder's path). Each export file in a folder is sent whole; only when the server has confirmed it is the file
/// zipped into the folder's <c>processed</c> subfolder and removed. Until then it stays where it is, so a server that cannot be
/// reached costs nothing: the next round sends it again. A file the server will not take is moved to <c>rejected</c>.
/// </summary>
public sealed class FolderPoller : BackgroundService
{
    private readonly AgentRuntime _runtime;
    private readonly AgentStateStore _state;
    private readonly CloudClient _cloud;
    private readonly AgentOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<FolderPoller> _logger;

    // Sent but not yet zipped away (the zip failed): not sent a second time, only moved again. Keyed by path, size and time.
    private readonly HashSet<string> _sent = [];

    public FolderPoller(AgentRuntime runtime, AgentStateStore state, CloudClient cloud, IOptions<AgentOptions> options, TimeProvider clock, ILogger<FolderPoller> logger)
    {
        _runtime = runtime;
        _state = state;
        _cloud = cloud;
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>Looks at one folder now. Public so the tests can drive a round without the timer.</summary>
    public async Task ScanAsync(AgentDeviceAssignment source, CancellationToken cancellationToken)
    {
        _state.Update(source.DeviceId, s => (s.Name, s.ExternalDeviceId, s.Host) = (source.Name, source.ExternalDeviceId, source.Host));

        if (!Directory.Exists(source.Host))
        {
            Fail(source, "FolderNotFound", "The folder was not found on this computer, or this service is not allowed to open it.");
            return;
        }

        IReadOnlyList<FileInfo> files;
        try
        {
            files = FolderFiles.Waiting(source.Host, TimeSpan.FromSeconds(Math.Max(0, _options.FolderSettleSeconds)), _clock.GetLocalNow().DateTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail(source, "Other", "The folder could not be read.");
            return;
        }

        _state.Update(source.DeviceId, s =>
        {
            s.ConnectionState = AgentProtocol.Connected;
            (s.ErrorCode, s.ErrorMessage, s.LastContactAt) = (string.Empty, string.Empty, _clock.GetLocalNow());
        });

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await HandleAsync(source, file, cancellationToken))
            {
                return;
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var config = _runtime.Config;
            var folders = config.Devices.Where(d => d.DriverKey == AgentProtocol.FolderDriver).ToList();
            foreach (var folder in folders)
            {
                try
                {
                    await ScanAsync(folder, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Reading the folder {Folder} failed unexpectedly.", folder.Name);
                    Fail(folder, "Other", "The folder could not be read.");
                }
            }

            try
            {
                // With nothing to watch yet, look again soon: the first configuration is on its way.
                await Task.Delay(TimeSpan.FromSeconds(folders.Count == 0 ? 5 : Math.Clamp(config.PollIntervalSeconds, 5, 600)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Sends one file and puts it away. False when the server cannot be reached: the rest of the folder waits for the next round.</summary>
    private async Task<bool> HandleAsync(AgentDeviceAssignment source, FileInfo file, CancellationToken cancellationToken)
    {
        var now = _clock.GetLocalNow().DateTime;
        var key = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}";

        if (!_sent.Contains(key))
        {
            if (file.Length is 0 or > AgentProtocol.MaxFileBytes)
            {
                Refuse(source, file, file.Length == 0 ? "The file is empty." : $"The file is larger than {AgentProtocol.MaxFileBytes / (1024 * 1024)} MB.", now);
                return true;
            }

            byte[] content;
            try
            {
                content = await File.ReadAllBytesAsync(file.FullName, cancellationToken);
            }
            catch (IOException)
            {
                // Still open in the program that writes it: not yet.
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }

            var delivery = await _cloud.SendFileAsync(source.DeviceId, file.Name, content, cancellationToken);
            switch (delivery.Outcome)
            {
                case PunchDelivery.Refused:
                    Refuse(source, file, delivery.Message.Length > 0 ? delivery.Message : "The server did not take the file.", now);
                    return true;

                case PunchDelivery.Retry:
                    _runtime.Unreachable(_cloud.LastProblem);
                    _logger.LogWarning("The file {File} is waiting: {Problem}", file.Name, _cloud.LastProblem);
                    return false;
            }

            _runtime.Reached();
            _sent.Add(key);
            _state.Update(source.DeviceId, s =>
            {
                (s.LastExtractionAt, s.LastExtractionCount) = (_clock.GetLocalNow(), delivery.Records);
                s.TotalExtracted += delivery.Records;
                s.TotalDelivered += delivery.Records;
            });
            _logger.LogInformation("Sent {File} from {Folder}: {Count} punches.", file.Name, source.Name, delivery.Records);
        }

        try
        {
            FolderFiles.Archive(file, now);
            _sent.Remove(key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The server has the file. It stays here until it can be put away, and is not sent again.
            _logger.LogWarning("The file {File} was sent but could not be zipped into the processed folder: {Message}", file.Name, ex.Message);
            _state.Update(source.DeviceId, s => (s.ErrorCode, s.ErrorMessage) = ("Other", $"{file.Name} was sent but could not be moved to the processed folder."));
        }

        return true;
    }

    private void Refuse(AgentDeviceAssignment source, FileInfo file, string reason, DateTime now)
    {
        _logger.LogError("The file {File} in {Folder} was refused: {Reason} It was moved to the rejected folder.", file.Name, source.Name, reason);
        var name = file.Name;
        try
        {
            FolderFiles.SetAside(file, reason, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The file {File} could not be moved to the rejected folder: {Message}", name, ex.Message);
        }

        _state.Update(source.DeviceId, s => (s.ErrorCode, s.ErrorMessage) = (string.Empty, $"{name} was refused: {reason}"));
    }

    private void Fail(AgentDeviceAssignment source, string code, string message)
    {
        _logger.LogWarning("The folder {Folder} could not be read ({Code}): {Message}", source.Name, code, message);
        _state.Update(source.DeviceId, s =>
        {
            s.ConnectionState = AgentProtocol.Unreachable;
            (s.ErrorCode, s.ErrorMessage) = (AgentProtocol.ErrorCodes.Contains(code) ? code : "Other", message);
        });
    }
}
