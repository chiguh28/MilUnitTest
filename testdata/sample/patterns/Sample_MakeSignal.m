function Sample_MakeSignal(file)
% Create the signal objects in a data dictionary.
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
dd = Simulink.data.dictionary.create(file);
sec = getSection(dd, 'Design Data');
addEntry(sec, 'B_FanOn', B_FanOn);
addEntry(sec, 'U2_FanTime', U2_FanTime);
addEntry(sec, 'B_PumpReq', B_PumpReq);
addEntry(sec, 'U2_PumpTime', U2_PumpTime);
addEntry(sec, 'U1_PumpDuty', U1_PumpDuty);
addEntry(sec, 'B_ValveAct', B_ValveAct);
addEntry(sec, 'S2_ValvePos', S2_ValvePos);
saveChanges(dd);
close(dd);
end
