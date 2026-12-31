using System.Threading.Tasks;
using ControlBee.Constants;
using ControlBee.Interfaces;
using ControlBee.Models;
using ControlBee.Sequences;
using ControlBee.Services;
using ControlBee.TestUtils;
using ControlBeeAbstract.Constants;
using ControlBeeAbstract.Devices;
using ControlBeeTest.TestUtils;
using JetBrains.Annotations;
using Moq;
using Xunit;
using Assert = Xunit.Assert;

// ReSharper disable CompareOfFloatsByEqualityOperator

namespace ControlBee.Tests.Sequences;

[TestSubject(typeof(InitializeSequence))]
public class InitializeSequenceTest : ActorFactoryBase
{
    private IMotionDevice SetupDevice()
    {
        SystemPropertiesDataSource.ReadFromString(
            """
              testActor:
                X:
                  DeviceName: MyDevice
                  Channel: 0
                Y:
                  DeviceName: MyDevice
                  Channel: 1
                Z:
                  DeviceName: MyDevice
                  Channel: 2
            """
        );

        var device = Mock.Of<IMotionDevice>();
        DeviceManager.Add("MyDevice", device);
        return device;
    }

    [Fact]
    public void NormalTest()
    {
        Recreate(
            new ActorFactoryBaseConfig
            {
                SystemConfigurations = new SystemConfigurations { FakeMode = true },
                InitializeSequenceFactory = new InitializeSequenceFactory(
                    new SystemConfigurations { FakeMode = false }
                ),
            }
        );
        SetupDevice();

        var testActor = ActorFactory.Create<TestActor>("testActor");
        var axisX = (FakeAxis)testActor.X;
        var axisY = (FakeAxis)testActor.Y;
        var axisZ = (FakeAxis)testActor.Z;

        ScenarioFlowTester.Setup([
            [
                new ConditionStep(() => testActor.X.GetPosition() < -0.1),
                new BehaviorStep(() => axisX.SetSensorValue(AxisSensorType.Home, true)),
                new ConditionStep(() => testActor.X.GetPosition() > -0.08),
                new BehaviorStep(() => axisX.SetSensorValue(AxisSensorType.Home, false)),
                new ConditionStep(() => testActor.X.GetPosition() < -0.09),
                new BehaviorStep(() => axisX.SetSensorValue(AxisSensorType.Home, true)),
                new ConditionStep(() => testActor.X.GetPosition() == 10.0),
            ],
            [
                new ConditionStep(() => testActor.Y.GetPosition() < -0.1),
                new BehaviorStep(() => axisY.SetSensorValue(AxisSensorType.Home, true)),
                new ConditionStep(() => testActor.Y.GetPosition() > -0.08),
                new BehaviorStep(() => axisY.SetSensorValue(AxisSensorType.Home, false)),
                new ConditionStep(() => testActor.Y.GetPosition() < -0.09),
                new BehaviorStep(() => axisY.SetSensorValue(AxisSensorType.Home, true)),
                new ConditionStep(() => testActor.Y.GetPosition() == 10.0),
            ],
            [
                new ConditionStep(() => testActor.Z.GetPosition() < -0.1),
                new BehaviorStep(() => axisZ.SetSensorValue(AxisSensorType.Home, true)),
                new ConditionStep(() => testActor.Z.GetPosition() > -0.08),
                new BehaviorStep(() => axisZ.SetSensorValue(AxisSensorType.Home, false)),
                new ConditionStep(() => testActor.Z.GetPosition() < -0.09),
                new BehaviorStep(() => axisZ.SetSensorValue(AxisSensorType.Home, true)),
                new ConditionStep(() => testActor.Z.GetPosition() == 10.0),
            ],
        ]);

        testActor.Start();
        testActor.Send(new Message(EmptyActor.Instance, "_initialize"));
        testActor.Send(new Message(EmptyActor.Instance, "_terminate"));
        testActor.Join();
        Assert.True(ScenarioFlowTester.Complete);
    }

    [Fact]
    public void AlarmWhileMovingToInitPosTest()
    {
        Recreate(
            new ActorFactoryBaseConfig
            {
                SystemConfigurations = new SystemConfigurations { FakeMode = false },
            }
        );
        SystemPropertiesDataSource.ReadFromString(
            """
              testActor:
                Z:
                  DeviceName: MyDevice
                  Channel: 2
                  InitSensorType: None
            """
        );
        var enabled = false;
        var alarmed = false;
        var device = Mock.Of<IMotionDevice>();
        Mock.Get(device)
            .Setup(m => m.Enable(2, It.IsAny<bool>()))
            .Callback((int _, bool value) => enabled = value);
        Mock.Get(device).Setup(m => m.IsEnabled(2)).Returns(() => enabled);
        Mock.Get(device).Setup(m => m.IsAlarmed(2)).Returns(() => alarmed);
        Mock.Get(device)
            .Setup(m =>
                m.JerkRatioSCurveMove(
                    2,
                    10.0,
                    It.IsAny<double>(),
                    It.IsAny<double>(),
                    It.IsAny<double>(),
                    It.IsAny<double>(),
                    It.IsAny<double>()
                )
            )
            .Callback(() => alarmed = true);
        DeviceManager.Add("MyDevice", device);

        var testActor = ActorFactory.Create<TestActor>("testActor");
        testActor.Start();
        testActor.Send(new Message(EmptyActor.Instance, "_initialize"));
        testActor.Send(new Message(EmptyActor.Instance, "_terminate"));
        testActor.Join();

        Assert.True(alarmed);
        Assert.False(testActor.Z.IsInitialized());
        Assert.False(testActor.X.IsInitialized());
    }

    private class TestActor : Actor
    {
        public readonly IAxis X;
        public readonly IAxis Y;
        public readonly IAxis Z;

        public TestActor(ActorConfig config)
            : base(config)
        {
            X = config.AxisFactory.Create();
            Y = config.AxisFactory.Create();
            Z = config.AxisFactory.Create();

            X.GetInitPos()[0] = 10.0;
            Y.GetInitPos()[0] = 10.0;
            Z.GetInitPos()[0] = 10.0;

            X.GetInitSpeed().Velocity = 1.0;
            Y.GetInitSpeed().Velocity = 1.0;
            Z.GetInitSpeed().Velocity = 1.0;

            ((Axis)X).InitDirection = AxisDirection.Negative;
            ((Axis)Y).InitDirection = AxisDirection.Negative;
            ((Axis)Z).InitDirection = AxisDirection.Negative;
        }

        protected override bool ProcessMessage(Message message)
        {
            if (message.Name == "_initialize")
            {
                Z.Initialize();
                Task.WaitAll(
                    TimeManager.RunTask(() =>
                    {
                        X.Initialize();
                        return 0;
                    }),
                    TimeManager.RunTask(() =>
                    {
                        Y.Initialize();
                        return 0;
                    })
                );
                return true;
            }

            return base.ProcessMessage(message);
        }
    }
}
