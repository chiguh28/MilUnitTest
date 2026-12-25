function Sample_MakeSignal(file)
% Create the signal objects and save them to a MAT file.
B_FanOn = Simulink.Signal;
B_FanOn.DataType = 'boolean';
U2_FanTime = Simulink.Signal;
U2_FanTime.DataType = 'uint16';
B_PumpReq = Simulink.Signal;
B_PumpReq.DataType = 'boolean';
U2_PumpTime = Simulink.Signal;
U2_PumpTime.DataType = 'uint16';
U1_PumpDuty = Simulink.Signal;
U1_PumpDuty.DataType = 'uint8';
B_ValveAct = Simulink.Signal;
B_ValveAct.DataType = 'boolean';
S2_ValvePos = Simulink.Signal;
S2_ValvePos.DataType = 'int16';
save(file, 'B_FanOn', 'U2_FanTime', 'B_PumpReq', 'U2_PumpTime', 'U1_PumpDuty', 'B_ValveAct', 'S2_ValvePos');
end
