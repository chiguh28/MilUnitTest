"""見本ライブラリ Sample_Lib.mdl を作る。使い方: python testdata/make_patterns.py
入力は接頭辞つきの信号1本ずつ、出力はシグナルオブジェクトつきの信号を Bus Creator で1本にまとめる。"""
import os, re
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'sample', 'patterns')
TYPE = {'B': 'boolean', 'U1': 'uint8', 'U2': 'uint16', 'U4': 'uint32', 'S1': 'int8', 'S2': 'int16', 'S4': 'int32'}
signals = []


class Sys:
    def __init__(self): self.b, self.l = {}, []

    def add(self, kind, name, x, y, w=30, h=30, nin=0, nout=1, sub=None, **p):
        self.b[name] = dict(kind=kind, x=x, y=y, w=w, h=h, nin=nin, nout=nout, sub=sub, p=p, sig={}); return self

    def inp(self, name, y, x=30):
        n = sum(b['kind'] == 'Inport' for b in self.b.values()) + 1
        return self.add('Inport', name, x, y - 7, 30, 14, 0, 1, Port=str(n))

    def out(self, name, y, x):
        n = sum(b['kind'] == 'Outport' for b in self.b.values()) + 1
        return self.add('Outport', name, x, y - 7, 30, 14, 1, 0, Port=str(n))

    def const(self, name, value, typ, x, y): return self.add('Constant', name, x, y - 10, 60, 20, Value=value, OutDataTypeStr=typ)
    def rel(self, name, op, x, y): return self.add('RelationalOperator', name, x, y, 30, 50, 2, Operator=op, OutDataTypeStr='boolean')
    def logic(self, name, op, x, y, n=2): return self.add('Logic', name, x, y, 30, 50, n, Operator=op, Inputs=str(n), OutDataTypeStr='boolean')
    def switch(self, name, x, y): return self.add('Switch', name, x, y, 30, 90, 3, Criteria='u2 ~= 0')
    def sum(self, name, signs, typ, x, y): return self.add('Sum', name, x, y, 30, 50, len(signs), Inputs=signs, OutDataTypeStr=typ, SaturateOnIntegerOverflow='on')
    def minmax(self, name, f, typ, x, y): return self.add('MinMax', name, x, y, 30, 50, 2, Function=f, Inputs='2', OutDataTypeStr=typ)
    def subsys(self, name, sub, x, y, w=140, h=120):
        n = lambda k: sum(b['kind'] == k for b in sub.b.values())
        return self.add('SubSystem', name, x, y, w, h, n('Inport'), n('Outport'), sub)

    def line(self, src, *dst):
        """'Block/1' から 'Block/1' へ。1本の出力は1回の呼び出しでまとめる"""
        self.l.append((src, dst)); return self

    def signal(self, src, name):
        """線に名前を付け、シグナルオブジェクトに結びつける"""
        b, p = src.split('/'); self.b[b]['sig'][int(p)] = name; signals.append(name); return self

    def bus(self, x, y, *src):
        """src: (接続元, 信号名)。Bus Creator でまとめて Outport へ"""
        n = len(src); self.add('BusCreator', 'BusOut', x, y, 5, 40 * n, n, Inputs=str(n), DisplayOption='bar', ShowName='off')
        self.out('OutBus', y + 20 * n, x + 100).line('BusOut/1', 'OutBus/1')
        for s, name in src: self.signal(s, name)
        return self

    def at(self, ref, side):
        n, p = ref.split('/'); b = self.b[n]; c = b['nin' if side == 'in' else 'nout']
        return (b['x'] if side == 'in' else b['x'] + b['w'], round(b['y'] + b['h'] * (2 * int(p) - 1) / (2 * c)))

    def text(self, name, ind):
        t = ' ' * ind; r = f'{t}System {{\n{t}  Name "{name}"\n'
        for n, b in self.b.items():
            r += f'{t}  Block {{\n{t}    BlockType {b["kind"]}\n{t}    Name "{n}"\n'
            if b['nin'] + b['nout'] and b['kind'] not in ('Inport', 'Outport', 'Constant'): r += f'{t}    Ports [{b["nin"]}, {b["nout"]}]\n'
            r += f'{t}    Position [{b["x"]}, {b["y"]}, {b["x"] + b["w"]}, {b["y"] + b["h"]}]\n'
            for k, v in b['p'].items(): r += f'{t}    {k} "{v}"\n'
            for p, s in b['sig'].items(): r += f'{t}    Port {{\n{t}      PortNumber {p}\n{t}      Name "{s}"\n{t}      MustResolveToSignalObject on\n{t}    }}\n'
            if b['sub']: r += b['sub'].text(n, ind + 4)
            r += f'{t}  }}\n'
        for src, dst in self.l:
            n, p = src.split('/'); a = self.at(src, 'out'); sig = self.b[n]['sig'].get(int(p))
            r += f'{t}  Line {{\n' + (f'{t}    Name "{sig}"\n' if sig else '') + f'{t}    SrcBlock "{n}"\n{t}    SrcPort {p}\n'
            def end(d, start, pad):
                m, q = d.split('/'); e = self.at(d, 'in'); dy = e[1] - start[1]; mid = max(10, min(20 + 8 * int(q), e[0] - start[0] - 10)) if e[0] > start[0] else 20
                return (f'{pad}Points [{mid}, 0; 0, {dy}]\n' if dy else '') + f'{pad}DstBlock "{m}"\n{pad}DstPort {q}\n'
            if len(dst) == 1: r += end(dst[0], a, t + '    ')
            else:
                r += f'{t}    Points [10, 0]\n'
                for d in dst: r += f'{t}    Branch {{\n' + end(d, (a[0] + 10, a[1]), t + '      ') + f'{t}    }}\n'
            r += f'{t}  }}\n'
        return r + f'{t}}}\n'


# ---- パターン1: トップのサブシステムにロジックを直接並べる ----
def fan():
    s = Sys().inp('S2_Thw', 52).inp('B_AcSw', 130).inp('U2_VehSpd', 210).inp('U2_FanTime_old', 330)
    s.const('ThwOn', 'cThwOn', 'int16', 30, 90).const('SpdLim', 'cSpdLim', 'uint16', 30, 250).const('One', '1', 'uint16', 30, 370).const('FanDly', 'cFanDly', 'uint16', 230, 400).const('Zero', '0', 'uint16', 330, 450)
    s.rel('Hot', '>=', 150, 45).rel('Slow', '<', 150, 200).logic('Req', 'OR', 230, 75).logic('Enable', 'AND', 310, 150).sum('Add', '++', 'uint16', 150, 325).minmax('Limit', 'min', 'uint16', 330, 340)
    s.switch('Hold', 430, 280).const('FanDly2', 'cFanDly', 'uint16', 510, 250).rel('Reach', '>=', 580, 180)
    s.line('S2_Thw/1', 'Hot/1').line('ThwOn/1', 'Hot/2').line('Hot/1', 'Req/1').line('B_AcSw/1', 'Req/2').line('U2_VehSpd/1', 'Slow/1').line('SpdLim/1', 'Slow/2').line('Req/1', 'Enable/1').line('Slow/1', 'Enable/2')
    s.line('U2_FanTime_old/1', 'Add/1').line('One/1', 'Add/2').line('Add/1', 'Limit/1').line('FanDly/1', 'Limit/2').line('Limit/1', 'Hold/1').line('Enable/1', 'Hold/2').line('Zero/1', 'Hold/3')
    s.bus(720, 190, ('Reach/1', 'B_FanOn'), ('Hold/1', 'U2_FanTime'))
    return s.line('Hold/1', 'Reach/1', 'BusOut/2').line('FanDly2/1', 'Reach/2').line('Reach/1', 'BusOut/1')


# ---- パターン2: 中にサブシステムが3つ ----
def pump():
    j = Sys().inp('BatVol', 52).inp('IgSw', 130).const('VolMin', 'cVolMin', 'uint8', 30, 90).rel('VolOk', '>=', 150, 45).logic('And', 'AND', 240, 70).out('Req', 95, 330)
    j.line('BatVol/1', 'VolOk/1').line('VolMin/1', 'VolOk/2').line('VolOk/1', 'And/1').line('IgSw/1', 'And/2').line('And/1', 'Req/1')
    c = Sys().inp('Req', 170).inp('Time_old', 60).const('One', '1', 'uint16', 30, 100).sum('Add', '++', 'uint16', 130, 55).const('Max', 'cPumpMax', 'uint16', 130, 130).minmax('Limit', 'min', 'uint16', 230, 80).const('Zero', '0', 'uint16', 230, 220).switch('Sw', 330, 90).out('Time', 135, 420)
    c.line('Time_old/1', 'Add/1').line('One/1', 'Add/2').line('Add/1', 'Limit/1').line('Max/1', 'Limit/2').line('Limit/1', 'Sw/1').line('Req/1', 'Sw/2').line('Zero/1', 'Sw/3').line('Sw/1', 'Time/1')
    d = Sys().inp('Req', 150).inp('Time', 230).const('BoostTime', 'cBoostTime', 'uint16', 30, 270).rel('Boost', '<', 130, 215).const('High', 'cDutyHigh', 'uint8', 130, 120).const('Low', 'cDutyLow', 'uint8', 130, 300).switch('SelDuty', 240, 180).const('Off', '0', 'uint8', 240, 310).switch('SelOn', 340, 110).out('Duty', 155, 430)
    d.line('Time/1', 'Boost/1').line('BoostTime/1', 'Boost/2').line('High/1', 'SelDuty/1').line('Boost/1', 'SelDuty/2').line('Low/1', 'SelDuty/3').line('SelDuty/1', 'SelOn/1').line('Req/1', 'SelOn/2').line('Off/1', 'SelOn/3').line('SelOn/1', 'Duty/1')
    s = Sys().inp('U1_BatVol', 80).inp('B_IgSw', 140).inp('U2_PumpTime_old', 270).subsys('JudgeReq', j, 150, 50).subsys('CntTime', c, 350, 180).subsys('CalcDuty', d, 550, 300)
    s.bus(780, 90, ('JudgeReq/1', 'B_PumpReq'), ('CntTime/1', 'U2_PumpTime'), ('CalcDuty/1', 'U1_PumpDuty'))
    s.line('U1_BatVol/1', 'JudgeReq/1').line('B_IgSw/1', 'JudgeReq/2').line('U2_PumpTime_old/1', 'CntTime/2')
    return s.line('JudgeReq/1', 'CntTime/1', 'CalcDuty/1', 'BusOut/1').line('CntTime/1', 'CalcDuty/2', 'BusOut/2').line('CalcDuty/1', 'BusOut/3')


# ---- パターン3: サブシステムの中にサブシステムが続く（5階層）。バスは1つ内側で作る ----
def valve():
    r = Sys().inp('Target', 60).inp('Pos_old', 160).const('Step', 'cStep', 'int16', 30, 110).sum('Up', '++', 'int16', 160, 145).minmax('Rate', 'min', 'int16', 260, 70).out('Pos', 95, 350)
    r.line('Target/1', 'Rate/1').line('Pos_old/1', 'Up/2').line('Step/1', 'Up/1').line('Up/1', 'Rate/2').line('Rate/1', 'Pos/1')
    m = Sys().inp('Cmd', 60).inp('Pos_old', 200).const('Max', 'cPosMax', 'int16', 30, 100).minmax('LimMax', 'min', 'int16', 130, 55).const('Min', 'cPosMin', 'int16', 130, 140).minmax('LimMin', 'max', 'int16', 230, 80).subsys('RateLimit', r, 340, 80).out('Pos', 140, 560)
    m.line('Cmd/1', 'LimMax/1').line('Max/1', 'LimMax/2').line('LimMax/1', 'LimMin/1').line('Min/1', 'LimMin/2').line('LimMin/1', 'RateLimit/1').line('Pos_old/1', 'RateLimit/2').line('RateLimit/1', 'Pos/1')
    c = Sys().inp('Req', 130).inp('Cmd', 60).inp('Pos_old', 270).const('Close', '0', 'int16', 130, 200).switch('SelCmd', 230, 85).subsys('PosLimit', m, 330, 130).out('Pos', 190, 550)
    c.line('Cmd/1', 'SelCmd/1').line('Req/1', 'SelCmd/2').line('Close/1', 'SelCmd/3').line('SelCmd/1', 'PosLimit/1').line('Pos_old/1', 'PosLimit/2').line('PosLimit/1', 'Pos/1')
    n = Sys().inp('OpenReq', 60).inp('Fail', 120).inp('Cmd', 200).inp('Pos_old', 280).add('Logic', 'Not', 130, 105, 30, 30, 1, Operator='NOT', OutDataTypeStr='boolean').logic('Allow', 'AND', 220, 65).subsys('ValveCalc', c, 350, 130, 140, 160)
    n.bus(640, 60, ('Allow/1', 'B_ValveAct'), ('ValveCalc/1', 'S2_ValvePos'))
    n.line('OpenReq/1', 'Allow/1').line('Fail/1', 'Not/1').line('Not/1', 'Allow/2').line('Allow/1', 'ValveCalc/1', 'BusOut/1').line('Cmd/1', 'ValveCalc/2').line('Pos_old/1', 'ValveCalc/3').line('ValveCalc/1', 'BusOut/2')
    s = Sys().inp('B_OpenReq', 70).inp('B_ValveFail', 110).inp('S2_ValveCmd', 150).inp('S2_ValvePos_old', 190).subsys('ValveMain', n, 180, 50, 160, 160).out('OutBus', 130, 430)
    for i, k in enumerate(['B_OpenReq', 'B_ValveFail', 'S2_ValveCmd', 'S2_ValvePos_old']): s.line(k + '/1', f'ValveMain/{i + 1}')
    return s.line('ValveMain/1', 'OutBus/1')


top = Sys().subsys('P1_FanCtrl', fan(), 40, 40, 180, 140).subsys('P2_PumpCtrl', pump(), 300, 40, 180, 140).subsys('P3_ValveCtrl', valve(), 560, 40, 180, 140)
head = 'Library {\n  Name "Sample_Lib"\n  Version 8.5\n  SavedCharacterEncoding "UTF-8"\n  LibraryType "BlockLibrary"\n  PreLoadFcn "Sample_Init"\n'
os.makedirs(OUT, exist_ok=True)
w = lambda n, t: open(os.path.join(OUT, n), 'w', encoding='utf-8', newline='\n').write(t)
w('Sample_Lib.mdl', head + top.text('Sample_Lib', 2) + '}\n')
w('Sample_Param.m', '''% Calibration constants for Sample_Lib
cPeriod = 0.01;     % period [s]
cThwOn = 95;        % fan on water temperature
cSpdLim = 60;       % vehicle speed limit
cFanDly = 5;        % fan on delay [step]
cVolMin = 10;       % battery voltage lower limit
cPumpMax = 1000;    % pump time upper limit [step]
cBoostTime = 3;     % boost duty time [step]
cDutyHigh = 100;    % boost duty [%]
cDutyLow = 40;      % normal duty [%]
cStep = 5;          % valve opening step
cPosMax = 100;      % valve position upper limit
cPosMin = 0;        % valve position lower limit
''')
mk = ''.join(f"{n} = Simulink.Signal;\n{n}.DataType = '{TYPE[n.split('_')[0]]}';\n" for n in signals)
w('Sample_MakeSignal.m', "function Sample_MakeSignal(file)\n% Create the signal objects in a data dictionary.\n" + mk + "dd = Simulink.data.dictionary.create(file);\nsec = getSection(dd, 'Design Data');\n" + ''.join(f"addEntry(sec, '{n}', {n});\n" for n in signals) + "saveChanges(dd);\nclose(dd);\nend\n")
w('Sample_Init.m', '''% PreLoadFcn of Sample_Lib: constants (M file). The signal objects are in
% Sample_Signal.sldd, which is created on the first load.
Sample_Param;
if exist(fullfile(pwd, 'Sample_Signal.sldd'), 'file') ~= 2
    Sample_MakeSignal(fullfile(pwd, 'Sample_Signal.sldd'));
end
''')
print('signals:', ' '.join(signals))
