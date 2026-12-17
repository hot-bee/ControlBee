using System.ComponentModel;
using ControlBee.Constants;
using ControlBee.Exceptions;
using ControlBee.Interfaces;
using ControlBee.Variables;
using ControlBeeAbstract.Devices;
using ControlBeeAbstract.Exceptions;

namespace ControlBee.Models;

public class BinaryActuator : ActorItem, IBinaryActuator
{
    private readonly IScenarioFlowTester _scenarioFlowTester;
    private readonly ISystemConfigurations _systemConfigurations;
    private readonly ITimeManager _timeManager;
    private IDigitalInput[] _inputsOn;
    private IDigitalInput[] _inputsOff;

    private bool? _actualOn;
    private bool _commandOn;
    private IDigitalOutput? _outputOff;
    private IDigitalOutput? _outputOn;

    private Task<ActuationResult>? _task;
    public IDialog OnTimeoutError = new DialogPlaceholder();
    public IDialog OffTimeoutError = new DialogPlaceholder();

    private enum ActuationResult
    {
        Completed,
        TimedOut,
        Aborted,
    }

    public BinaryActuator(
        ISystemConfigurations systemConfigurations,
        ITimeManager timeManager,
        IScenarioFlowTester scenarioFlowTester,
        IDigitalOutput? outputOn,
        IDigitalOutput? outputOff,
        IDigitalInput? inputOn,
        IDigitalInput? inputOff
    )
        : this(
            systemConfigurations,
            timeManager,
            scenarioFlowTester,
            outputOn,
            outputOff,
            inputOn == null ? null : [inputOn],
            inputOff == null ? null : [inputOff]
        ) { }

    public BinaryActuator(
        ISystemConfigurations systemConfigurations,
        ITimeManager timeManager,
        IScenarioFlowTester scenarioFlowTester,
        IDigitalOutput? outputOn,
        IDigitalOutput? outputOff,
        IDigitalInput[]? inputsOn,
        IDigitalInput[]? inputsOff
    )
    {
        _systemConfigurations = systemConfigurations;
        _timeManager = timeManager;
        _scenarioFlowTester = scenarioFlowTester;
        _outputOn = outputOn;
        _outputOff = outputOff;
        _inputsOn = inputsOn ?? [];
        _inputsOff = inputsOff ?? [];
        var timeoutScope = systemConfigurations.UseLocalTimeouts
            ? VariableScope.Local
            : VariableScope.Global;
        OffTimeout = new Variable<int>(timeoutScope, 5000);
        OnTimeout = new Variable<int>(timeoutScope, 5000);
        OffDelay = new Variable<int>(timeoutScope);
        OnDelay = new Variable<int>(timeoutScope);
        DelayBeforeOffDetect = new Variable<int>(timeoutScope);
        DelayBeforeOnDetect = new Variable<int>(timeoutScope);
        Subscribe();
    }

    protected bool? ActualOn
    {
        get => _actualOn;
        set
        {
            if (Equals(_actualOn, value))
                return;
            _actualOn = value;
            SendDataToUi(Guid.Empty);
        }
    }

    protected bool CommandOn
    {
        get => _commandOn;
        set
        {
            if (_commandOn == value)
                return;
            _commandOn = value;
            SendDataToUi(Guid.Empty);
        }
    }

    public void On()
    {
        SetOn(true);
    }

    public bool? IsOn(CommandActualType type = CommandActualType.Actual)
    {
        switch (type)
        {
            case CommandActualType.Command:
                return CommandOn;
            case CommandActualType.Actual:
                // ReSharper disable InvertIf
                if (_task is { IsCompleted: true })
                {
                    var result = _task.Result;
                    _task = null;
                    if (result == ActuationResult.Aborted)
                        throw new DeviceAbortedError();
                    if (result == ActuationResult.TimedOut)
                    {
                        (CommandOn ? OnTimeoutError : OffTimeoutError).Show();
                        throw new TimeoutError();
                    }
                }

                return ActualOn;
            // ReSharper restore InvertIf
        }

        throw new ValueError();
    }

    public bool? IsOff(CommandActualType type = CommandActualType.Actual)
    {
        return !IsOn(type);
    }

    public bool OnDetect()
    {
        if (_inputsOn.Length > 0)
            return _inputsOn.All(x => x.IsOnOrTrue());
        if (_inputsOff.Length > 0)
            return _inputsOff.All(x => x.IsOffOrTrue());
        return false;
    }

    public bool OffDetect()
    {
        if (_inputsOff.Length > 0)
            return _inputsOff.All(x => x.IsOnOrTrue());
        if (_inputsOn.Length > 0)
            return _inputsOn.All(x => x.IsOffOrTrue());
        return false;
    }

    public void OnAndWait()
    {
        SetOnAndWait(true);
    }

    public void OffAndWait()
    {
        SetOnAndWait(false);
    }

    public void SetOnAndWait(bool value)
    {
        SetOn(value);
        Wait();
    }

    public override bool ProcessMessage(ActorItemMessage message)
    {
        switch (message.Name)
        {
            case "_itemDataRead":
                SendDataToUi(message.Id);
                return true;
            case "_itemDataWrite":
                SetOn((bool)message.DictPayload!["On"]!);
                return true;
        }

        return base.ProcessMessage(message);
    }

    public void ReplacePlaceholder(PlaceholderManager manager)
    {
        Unsubscribe();
        _outputOn = manager.TryGet(_outputOn);
        _outputOff = manager.TryGet(_outputOff);
        for (var i = 0; i < _inputsOn.Length; i++)
            _inputsOn[i] = manager.TryGet(_inputsOn[i]);
        for (var i = 0; i < _inputsOff.Length; i++)
            _inputsOff[i] = manager.TryGet(_inputsOff[i]);
        Subscribe();
    }

    public void Off()
    {
        SetOn(false);
    }

    private bool IsAborted()
    {
        return (_outputOn?.IsAborted() ?? false) || (_outputOff?.IsAborted() ?? false);
    }

    public void Wait()
    {
        if (_task == null)
            return;
        _task.Wait();
        if (IsAborted())
            throw new DeviceAbortedError();
        _ = IsOn();
    }

    public void AbortDevice()
    {
        _outputOn?.AbortDevice();
        _outputOff?.AbortDevice();
    }

    public void ResetAbort()
    {
        _outputOn?.ResetAbort();
        _outputOff?.ResetAbort();
    }

    private void SetOn(bool on)
    {
        if (IsAborted())
            throw new DeviceAbortedError();
        Wait();
        if (ActualOn == on)
            return;
        ActualOn = null;
        CommandOn = on;
        _outputOn?.SetOn(CommandOn);
        _outputOff?.SetOn(!CommandOn);
        foreach (var inputOn in _inputsOn)
            if (inputOn is FakeDigitalInput fakeInputOn)
                fakeInputOn.On = on;
        foreach (var inputOff in _inputsOff)
            if (inputOff is FakeDigitalInput fakeInputOff)
                fakeInputOff.On = !on;

        var delayBeforeDetect = on ? DelayBeforeOnDetect.Value : DelayBeforeOffDetect.Value;
        var delay = on ? OnDelay.Value : OffDelay.Value;
        var timeout = on ? OnTimeout.Value : OffTimeout.Value;
        _task = TimeManager.RunTask(() =>
        {
            _timeManager.Sleep(delayBeforeDetect);

            var watch = _timeManager.CreateWatch();
            while (true)
            {
                if (IsAborted())
                    return ActuationResult.Aborted;
                if (CommandOn && OnDetect())
                    break;
                if (!CommandOn && OffDetect())
                    break;
                if (_inputsOn.Length == 0 && _inputsOff.Length == 0)
                    break;
                if (watch.ElapsedMilliseconds >= timeout)
                    return ActuationResult.TimedOut;

                _timeManager.Sleep(1);
                _scenarioFlowTester.OnCheckpoint();
            }

            _timeManager.Sleep(delay);

            ActualOn = CommandOn;
            return ActuationResult.Completed;
        });
    }

    private void Unsubscribe()
    {
        foreach (var inputOff in _inputsOff)
            inputOff.ActualOnChanged -= InputOffOnActualOnChanged;
        foreach (var inputOn in _inputsOn)
            inputOn.ActualOnChanged -= InputOffOnActualOnChanged;
    }

    private void Subscribe()
    {
        foreach (var inputOff in _inputsOff)
            inputOff.ActualOnChanged += InputOffOnActualOnChanged;
        foreach (var inputOn in _inputsOn)
            inputOn.ActualOnChanged += InputOffOnActualOnChanged;
    }

    private void InputOffOnActualOnChanged(object? sender, bool e)
    {
        SendDataToUi(Guid.Empty);
    }

    private void SendDataToUi(Guid requestId)
    {
        var payload = new Dictionary<string, object?>
        {
            ["CommandOn"] = CommandOn,
            ["ActualOn"] = ActualOn, // Do not call IsOn, or it will cause a recursive call issue.
            [nameof(OffDetect)] = OffDetect(),
            [nameof(OnDetect)] = OnDetect(),
        };
        Actor.Ui?.Send(
            new ActorItemMessage(requestId, Actor, ItemPath, "_itemDataChanged", payload)
        );
    }

    public override void PostInit()
    {
        base.PostInit();
        if (_outputOn != null)
        {
            if (_outputOn.IsOn(CommandActualType.Command) is true)
                FollowCoil(true);
            _outputOn.CommandOnChanged += OutputOnOnCommandOnChanged;
        }

        if (_outputOff != null)
        {
            if (_outputOff.IsOn(CommandActualType.Command) is true)
                FollowCoil(false);
            _outputOff.CommandOnChanged += OutputOffOnCommandOnChanged;
        }
    }

    private void OutputOnOnCommandOnChanged(object? sender, bool e) => FollowCoil(e);

    private void OutputOffOnCommandOnChanged(object? sender, bool e) => FollowCoil(!e);

    private void FollowCoil(bool on)
    {
        if (on == CommandOn)
            return;
        CommandOn = on;
        ActualOn = null;
    }

    #region Timeouts

    public Variable<int> OffTimeout = null!;
    public Variable<int> OnTimeout = null!;

    // OffDelay/OnDelay run after detection. Saved values are keyed by variable name, so renaming
    // them would reset the delays already set on deployed machines to 0.
    public Variable<int> OffDelay = null!;
    public Variable<int> OnDelay = null!;
    public Variable<int> DelayBeforeOffDetect = null!;
    public Variable<int> DelayBeforeOnDetect = null!;

    #endregion
}
