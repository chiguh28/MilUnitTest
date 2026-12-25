function h = mut_harness(job, libName, workDir)
%MUT_HARNESS Build a test harness model around a copy of the target block.
% h.mdl     harness model name (saved in workDir, closed by mut_main)
% h.sut     path of the copied block
% h.inNum   job input number of each harness root Inport (port order)
% h.inType  compiled data type of each harness root Inport
% h.nOut    number of harness root Outports
% Bus outputs are split into their elements. Vector, matrix and bus inputs are
% not supported.

srcRoot = regexp(job.block, '^([^/]|//)+', 'match', 'once');
if ~strcmp(srcRoot, libName)
    error('mut:block', 'Block path "%s" does not start with model name "%s".', job.block, libName);
end
srcType = get_param(job.block, 'BlockType');
if ~strcmp(srcType, 'SubSystem')
    error('mut:block', 'Target must be a subsystem, got BlockType %s.', srcType);
end

stamp = regexprep(datestr(now, 'HHMMSSFFF'), '\D', '');
mdl = ['mut_h' stamp];
while bdIsLoaded(mdl)
    mdl = [mdl 'x']; %#ok<AGROW>
end
new_system(mdl);
load_system(mdl);
ts = sprintf('%.17g', job.ts);
sut = [mdl '/SUT'];
add_block(job.block, sut, 'Position', [300 50 500 450]);
local_break_links(sut);

% Configuration set explicitly: a library has none to inherit.
set_param(mdl, 'SolverType', 'Fixed-step', 'Solver', 'FixedStepDiscrete', ...
    'FixedStep', ts, 'StartTime', '0', 'StopTime', sprintf('%.17g', 10 * job.ts), ...
    'SimulationMode', 'normal', 'SaveTime', 'on', 'TimeSaveName', 'tout', ...
    'SaveState', 'off', 'SaveFinalState', 'off', 'SaveOutput', 'on', ...
    'OutputSaveName', 'yout', 'SaveFormat', 'StructureWithTime', ...
    'LimitDataPoints', 'off', 'SignalLogging', 'off', 'LoadExternalInput', 'off');
local_try_set(mdl, 'BlockReduction', 'off');
local_try_set(mdl, 'SignalResolutionControl', 'UseLocalSettings');
local_try_set(mdl, 'Decimation', '1');

ph = get_param(sut, 'PortHandles');
kinds = {job.in.kind};
isData = strcmp(kinds, 'in') | strcmp(kinds, 'old');
isEn = strcmp(kinds, 'enable');
isTr = strcmp(kinds, 'trigger');
if any(~(isData | isEn | isTr))
    error('mut:job', 'Unknown input kind in job.');
end
if sum(isData) ~= numel(ph.Inport) || sum(isEn) ~= numel(ph.Enable) ...
        || sum(isTr) ~= numel(ph.Trigger)
    error('mut:job', ['Input list does not match the block: block has %d in / %d enable / ' ...
        '%d trigger ports, job has %d / %d / %d.'], numel(ph.Inport), numel(ph.Enable), ...
        numel(ph.Trigger), sum(isData), sum(isEn), sum(isTr));
end
if ~isequal(unique([job.out.port]), 1:numel(ph.Outport))
    error('mut:job', 'Output list does not cover the %d output ports of the block.', ...
        numel(ph.Outport));
end
if isfield(ph, 'Ifaction') && ~isempty(ph.Ifaction)
    error('mut:unsupported', 'If/Switch Case action subsystems are not supported.');
end
for i = 1:numel(ph.Trigger)
    tp = find_system(sut, 'SearchDepth', 1, 'LookUnderMasks', 'all', 'FollowLinks', 'on', ...
        'BlockType', 'TriggerPort');
    if ~isempty(tp) && strcmp(get_param(tp{1}, 'TriggerType'), 'function-call')
        error('mut:unsupported', 'Function-call subsystems are not supported.');
    end
end

outH = local_outputs(mdl, job.out, ph.Outport);

[~, order] = sort([job.in.num]);
in = job.in(order);
inNum = [];
dataPort = 0;
for i = 1:numel(in)
    switch in(i).kind
        case {'in', 'old'}
            dataPort = dataPort + 1;
            if in(i).num ~= dataPort
                error('mut:job', 'in/old numbers must be 1..N in Inport port order.');
            end
            dst = ph.Inport(dataPort);
        case 'enable'
            dst = ph.Enable(1);
        case 'trigger'
            dst = ph.Trigger(1);
    end
    y = 40 * i;
    if strcmp(in(i).kind, 'old') && in(i).fb ~= 0
        fb = in(i).fb;
        if fb < 1 || fb > numel(outH) || fb ~= round(fb)
            error('mut:job', 'Input %d: fb %g is not an output number.', in(i).num, fb);
        end
        ud = sprintf('%s/old%d', mdl, i);
        add_block('built-in/UnitDelay', ud, 'Position', [150 y 180 y+20]);
        init = in(i).init;
        if isempty(init)
            init = '0';
        end
        try
            set_param(ud, 'InitialCondition', init);
        catch
            set_param(ud, 'X0', init);  % older parameter name
        end
        set_param(ud, 'SampleTime', ts);
        udph = get_param(ud, 'PortHandles');
        add_line(mdl, outH(fb), udph.Inport(1));
        src = udph.Outport(1);
        if local_has_type(in(i).type)
            cv = sprintf('%s/conv%d', mdl, i);
            add_block('built-in/DataTypeConversion', cv, 'Position', [220 y 250 y+20]);
            set_param(cv, 'OutDataTypeStr', in(i).type);
            cvph = get_param(cv, 'PortHandles');
            add_line(mdl, src, cvph.Inport(1));
            src = cvph.Outport(1);
        end
        add_line(mdl, src, dst);
    else
        ip = sprintf('%s/u%d', mdl, i);
        add_block('built-in/Inport', ip, 'Position', [40 y 70 y+14]);
        type = in(i).type;
        if isempty(type)
            % Never assume double: an inherited type is decided by the caller.
            error('mut:type', 'Input %d (%s) has no data type.', in(i).num, in(i).name);
        end
        set_param(ip, 'OutDataTypeStr', type, 'SampleTime', ts, ...
            'Interpolate', 'off', 'PortDimensions', '1');
        % Ranges constrain Design Verifier. R2015a: confirm they are honored.
        if ~strcmp(type, 'boolean')
            if ~isempty(in(i).min)
                set_param(ip, 'OutMin', in(i).min);
            end
            if ~isempty(in(i).max)
                set_param(ip, 'OutMax', in(i).max);
            end
        end
        ipph = get_param(ip, 'PortHandles');
        add_line(mdl, ipph.Outport(1), dst);
        inNum(end+1) = in(i).num; %#ok<AGROW>
    end
end

nOut = numel(outH);
for i = 1:nOut
    op = sprintf('%s/y%d', mdl, i);
    add_block('built-in/Outport', op, 'Position', [600 40*i 630 40*i+14]);
    opph = get_param(op, 'PortHandles');
    add_line(mdl, outH(i), opph.Inport(1));
end

% Compile once to reject vectors/buses and to learn the input data types.
feval(mdl, [], [], [], 'compile');
try
    local_check_scalar([ph.Inport ph.Enable ph.Trigger], 'input', sut);
    local_check_scalar(outH, 'output', sut);
    inType = cell(1, numel(inNum));
    ports = find_system(mdl, 'SearchDepth', 1, 'BlockType', 'Inport');
    for i = 1:numel(ports)
        k = str2double(get_param(ports{i}, 'Port'));
        pp = get_param(ports{i}, 'PortHandles');
        inType{k} = get_param(pp.Outport(1), 'CompiledPortDataType');
    end
catch err
    feval(mdl, [], [], [], 'term');
    rethrow(err);
end
feval(mdl, [], [], [], 'term');

save_system(mdl, fullfile(workDir, [mdl '.slx']));
h = struct('mdl', mdl, 'sut', sut, 'inNum', inNum, 'inType', {inType}, 'nOut', nOut);
end

function outH = local_outputs(mdl, out, ports)
% Port handle of every job output. Bus outputs go through a Bus Selector.
% Elements are matched by position: the job lists them in Bus Creator order.
outH = zeros(1, numel(out));
for p = 1:numel(ports)
    idx = find([out.port] == p);
    if numel(idx) == 1 && isempty(out(idx).elem)
        outH(idx) = ports(p);
        continue
    end
    bs = sprintf('%s/bus%d', mdl, p);
    add_block('built-in/BusSelector', bs, 'Position', [540 60*p 545 60*p+50]);
    bh = get_param(bs, 'PortHandles');
    add_line(mdl, ports(p), bh.Inport(1));
    leaves = local_leaves(get_param(bs, 'InputSignals'), '');
    if numel(leaves) ~= numel(idx)
        error('mut:bus', 'Output port %d: the bus has %d signals (%s), the job has %d.', ...
            p, numel(leaves), strjoin(leaves, ', '), numel(idx));
    end
    for k = 1:numel(idx)
        if ~strcmp(leaves{k}, out(idx(k)).elem)
            warning('mut:bus', 'Bus signal %d is "%s", the job calls it "%s".', ...
                k, leaves{k}, out(idx(k)).elem);
        end
    end
    set_param(bs, 'OutputAsBus', 'off', 'OutputSignals', strjoin(leaves, ','));
    bh = get_param(bs, 'PortHandles');
    outH(idx) = bh.Outport;
end
end

function names = local_leaves(sig, prefix)
% InputSignals is a cell: 'name' for a signal, {'name', {...}} for a nested bus.
names = {};
for i = 1:numel(sig)
    s = sig{i};
    if ischar(s)
        names{end+1} = [prefix s]; %#ok<AGROW>
    else
        names = [names local_leaves(s{2}, [prefix s{1} '.'])]; %#ok<AGROW>
    end
end
end

function tf = local_has_type(type)
tf = ~isempty(type) && ~strncmp(type, 'Inherit', 7);
end

function local_try_set(mdl, name, value)
try
    set_param(mdl, name, value);
catch err
    warning('mut:config', 'Could not set %s: %s', name, err.message);
end
end

function local_break_links(sut)
% Make the copy self-contained so Stateflow charts appear as normal charts.
% Built-in Simulink library links are kept.
if ~strcmp(get_param(sut, 'LinkStatus'), 'none') && ~strcmp(get_param(sut, 'LinkStatus'), 'inactive')
    set_param(sut, 'LinkStatus', 'none');
end
for pass = 1:20
    links = find_system(sut, 'LookUnderMasks', 'all', 'FollowLinks', 'on', 'LinkStatus', 'resolved');
    changed = false;
    for i = 1:numel(links)
        try
            ref = get_param(links{i}, 'ReferenceBlock');
            if ~strncmp(ref, 'simulink', 8)
                set_param(links{i}, 'LinkStatus', 'none');
                changed = true;
            end
        catch err
            warning('mut:link', 'Could not break link %s: %s', links{i}, err.message);
        end
    end
    if ~changed
        break
    end
end
end

function local_check_scalar(ports, what, sut)
for i = 1:numel(ports)
    bus = get_param(ports(i), 'CompiledBusType');
    if ~isempty(bus) && ~strcmp(bus, 'NOT_BUS')
        error('mut:unsupported', 'Bus signals are not supported (%s port %d of %s).', what, i, sut);
    end
    dim = get_param(ports(i), 'CompiledPortDimensions');
    if numel(dim) < 2 || prod(double(dim(2:end))) ~= 1
        error('mut:unsupported', 'Vector/matrix signals are not supported (%s port %d of %s).', what, i, sut);
    end
end
end
