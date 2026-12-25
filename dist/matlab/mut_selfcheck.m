function mut_selfcheck(outDir)
%MUT_SELFCHECK Build a tiny library and run generate/run through mut_main.
% Writes selfcheck.txt into outDir (default: current folder).

if nargin < 1 || isempty(outDir)
    outDir = pwd;
end
if exist(outDir, 'dir') ~= 7
    mkdir(outDir);
end
here = fileparts(mfilename('fullpath'));
oldPath = path;
addpath(here);
pathCleaner = onCleanup(@() path(oldPath));

report = fullfile(outDir, 'selfcheck.txt');
fid = fopen(report, 'w', 'n', 'UTF-8');
if fid < 0
    error('mut:selfcheck', 'Cannot write %s', report);
end
closer = onCleanup(@() fclose(fid));
say(fid, 'mut_selfcheck %s', datestr(now));
say(fid, 'version: %s', version);
say(fid, 'computer: %s', computer);
try
    say(fid, 'slCharacterEncoding: %s', slCharacterEncoding);
catch err
    say(fid, 'slCharacterEncoding: %s', err.message);
end
v = ver;
for i = 1:numel(v)
    say(fid, 'ver: %s %s %s', v(i).Name, v(i).Version, v(i).Release);
end
names = {'Simulink', 'Simulink_Design_Verifier', 'SL_Verification_Validation', 'Stateflow'};
for i = 1:numel(names)
    say(fid, 'license test %s: %d', names{i}, license('test', names{i}));
end

work = tempname;
mkdir(work);
lib = 'mutsc_lib';
libFile = fullfile(work, [lib '.slx']);
blocks = {};
typed = false;
try
    if bdIsLoaded(lib)
        close_system(lib, 0);
    end
    local_make_lib(lib, work);
    blocks = {'Logic', 'Counter'};
    say(fid, 'STEP create library: OK');
catch err
    say(fid, 'STEP create library: NG %s', local_report(err));
end
if ~isempty(blocks)
    try
        local_make_chart(lib);
        blocks{end+1} = 'StateSys';
        say(fid, 'STEP create Stateflow chart: OK');
    catch err
        say(fid, 'STEP create Stateflow chart: SKIP %s', local_report(err));
        if ~isempty(find_system(lib, 'SearchDepth', 1, 'Name', 'StateSys'))
            delete_block([lib '/StateSys']);
        end
    end
    try
        local_make_typed(lib);
        typed = true;
        say(fid, 'STEP create inherited type block: OK');
    catch err
        say(fid, 'STEP create inherited type block: NG %s', local_report(err));
    end
    try
        save_system(lib, libFile);
        close_system(lib, 0);
        say(fid, 'STEP save library: OK');
    catch err
        say(fid, 'STEP save library: NG %s', local_report(err));
        blocks = {};
    end
end

% inherited types: read them from a model that uses the block
if typed && ~isempty(blocks)
    say(fid, '---- Typed ----');
    try
        callerFile = local_make_caller(lib, libFile, work);
        say(fid, 'STEP create caller model: OK');
        res = local_call(fullfile(work, 'Typed_types'), [local_job('types', libFile, lib, 'Typed') ...
            {sprintf('caller\t%s', strrep(callerFile, '\', '\\'))}]);
        local_dump(fid, res);
        ok = any(strcmp(res, sprintf('type\tin\t1\tuint16'))) ...
            && any(strcmp(res, sprintf('type\tout\t1\tuint16')));
        say(fid, 'STEP Typed read types from caller: %s', local_okng(ok));
        blocks{end+1} = 'Typed';
    catch err
        say(fid, 'STEP Typed read types from caller: NG %s', local_report(err));
    end
end

for b = 1:numel(blocks)
    name = blocks{b};
    say(fid, '---- %s ----', name);
    genCases = {};
    try
        res = local_call(fullfile(work, [name '_gen']), local_job('generate', libFile, lib, name));
        local_dump(fid, res);
        ok = any(strcmp(res, sprintf('status\tok'))) && any(strncmp(res, 'case', 4));
        say(fid, 'STEP %s generate: %s', name, local_okng(ok));
        if ok
            genCases = res(strncmp(res, 'case', 4) | strncmp(res, sprintf('u\t'), 2));
        end
    catch err
        say(fid, 'STEP %s generate: NG %s', name, local_report(err));
    end
    try
        [hand, expect] = local_hand(name);
        res = local_call(fullfile(work, [name '_run']), ...
            [local_job('run', libFile, lib, name) hand]);
        local_dump(fid, res);
        ok = any(strcmp(res, sprintf('status\tok'))) && any(strncmp(res, sprintf('y\t'), 2)) ...
            && any(strncmp(res, sprintf('cov\t'), 4));
        say(fid, 'STEP %s run (hand pattern): %s', name, local_okng(ok));
        if ~isempty(expect)
            say(fid, 'STEP %s output values: %s', name, local_okng(all(ismember(expect, res))));
        end
    catch err
        say(fid, 'STEP %s run: NG %s', name, local_report(err));
    end
    if ~isempty(genCases)
        try
            res = local_call(fullfile(work, [name '_rungen']), ...
                [local_job('run', libFile, lib, name) genCases]);
            local_dump(fid, res);
            say(fid, 'STEP %s run (generated pattern): %s', name, ...
                local_okng(any(strcmp(res, sprintf('status\tok')))));
        catch err
            say(fid, 'STEP %s run (generated): NG %s', name, local_report(err));
        end
    end
end

try
    [ok, msg] = rmdir(work, 's');
    if ~ok
        say(fid, 'temp folder not removed: %s (%s)', work, msg);
    end
catch err
    say(fid, 'temp folder not removed: %s', err.message);
end
say(fid, 'END');
fprintf('Self check written to %s\n', report);
end

function say(fid, varargin)
s = sprintf(varargin{:});
fprintf(fid, '%s\n', s);
fprintf('%s\n', s);
end

function s = local_okng(ok)
if ok
    s = 'OK';
else
    s = 'NG';
end
end

function s = local_report(err)
try
    s = getReport(err, 'basic', 'hyperlinks', 'off');
catch
    s = err.message;
end
end

function local_dump(fid, res)
for i = 1:numel(res)
    fprintf(fid, '  | %s\n', res{i});
end
end

function res = local_call(folder, lines)
mkdir(folder);
jobFile = fullfile(folder, 'job.txt');
fid = fopen(jobFile, 'w', 'n', 'UTF-8');
for i = 1:numel(lines)
    fprintf(fid, '%s\n', lines{i});
end
fclose(fid);
mut_main(jobFile);
resFile = fullfile(folder, 'result.txt');
fid = fopen(resFile, 'r', 'n', 'UTF-8');
if fid < 0
    error('mut:selfcheck', 'mut_main wrote no result.txt');
end
txt = fread(fid, inf, '*char')';
fclose(fid);
res = regexp(txt, '\r?\n', 'split');
res = res(~cellfun(@isempty, res));
end

function lines = local_job(cmd, libFile, lib, name)
t = char(9);
join = @(varargin) strjoin(varargin, t);
lines = {join('cmd', cmd), join('lib', strrep(libFile, '\', '\\')), ...
    join('block', [lib '/' name]), join('ts', '0.01'), join('maxtime', '60'), join('cov', '1')};
switch name
    case 'Logic'
        lines = [lines, {join('in', '1', 'a', 'in', 'boolean', '', '', '0', '0'), ...
            join('in', '2', 'b', 'in', 'boolean', '', '', '0', '0'), ...
            join('out', '1', 'both'), join('out', '2', 'gain')}];
    case 'Counter'
        lines = [lines, {join('in', '1', 'en', 'in', 'boolean', '', '', '0', '0'), ...
            join('in', '2', 'count_old', 'old', 'double', '0', '10', '0', '1'), ...
            join('out', '1', 'count')}];
    case 'Typed'
        type = 'uint16';
        if strcmp(cmd, 'types')
            type = '';
        end
        lines = [lines, {join('in', '1', 'x', 'in', type, '', '', '0', '0'), ...
            join('out', '1', 'y')}];
    case 'StateSys'
        lines = [lines, {join('in', '1', 'u', 'in', 'double', '0', '10', '0', '0'), ...
            join('out', '1', 'y')}];
end
end

function [lines, expect] = local_hand(name)
t = char(9);
join = @(varargin) strjoin(varargin, t);
expect = {};
switch name
    case 'Logic'
        lines = {join('case', '1', '3'), join('u', '1', '1', '0 1 1'), join('u', '1', '2', '1 1 0'), ...
            join('case', '2', '1'), join('u', '2', '1', '0'), join('u', '2', '2', '0')};
        expect = {join('y', '1', '1', '0 1 0'), join('y', '1', '2', '5 5 5'), ...
            join('y', '2', '2', '0')};
    case 'Counter'
        lines = {join('case', '1', '6'), join('u', '1', '1', '1 1 1 1 0 1')};
        expect = {join('y', '1', '1', '1 2 3 3 0 1')};
    case 'Typed'  % y = x >= 5 ? x + 1 : x
        lines = {join('case', '1', '4'), join('u', '1', '1', '0 7 7 0')};
        expect = {join('y', '1', '1', '0 8 8 0')};
    otherwise
        lines = {join('case', '1', '4'), join('u', '1', '1', '0 7 7 0')};
end
end

function local_make_lib(lib, work)
% constants M file (a script) next to the library: tests the fallback loader
fid = fopen(fullfile(work, 'mutsc_const.m'), 'w');
fprintf(fid, 'K_GAIN = 5;\nK_MAX = 3;\n');
fclose(fid);

new_system(lib, 'Library');
load_system(lib);

s = [lib '/Logic'];
local_subsystem(s, [50 50 150 150]);
add_block('built-in/Inport', [s '/a'], 'OutDataTypeStr', 'boolean', 'Position', [20 20 50 34]);
add_block('built-in/Inport', [s '/b'], 'OutDataTypeStr', 'boolean', 'Position', [20 80 50 94]);
add_block('built-in/Logic', [s '/And'], 'Operator', 'AND', 'Inputs', '2', 'Position', [100 20 130 60]);
add_block('built-in/Logic', [s '/Or'], 'Operator', 'OR', 'Inputs', '2', 'Position', [100 100 130 140]);
add_block('built-in/Constant', [s '/K'], 'Value', 'K_GAIN', 'Position', [100 70 130 90]);
add_block('built-in/Constant', [s '/Zero'], 'Value', '0', 'Position', [100 160 130 180]);
add_block('built-in/Switch', [s '/Sw'], 'Criteria', 'u2 ~= 0', 'Position', [200 90 230 150]);
add_block('built-in/Outport', [s '/both'], 'Position', [280 30 310 44]);
add_block('built-in/Outport', [s '/gain'], 'Position', [280 110 310 124]);
add_line(s, 'a/1', 'And/1');
add_line(s, 'b/1', 'And/2');
add_line(s, 'a/1', 'Or/1');
add_line(s, 'b/1', 'Or/2');
add_line(s, 'K/1', 'Sw/1');
add_line(s, 'Or/1', 'Sw/2');
add_line(s, 'Zero/1', 'Sw/3');
add_line(s, 'And/1', 'both/1');
add_line(s, 'Sw/1', 'gain/1');

% counter without Unit Delay: previous value comes in as count_old
% count = en ? (count_old < K_MAX ? count_old + 1 : K_MAX) : 0
s = [lib '/Counter'];
local_subsystem(s, [200 50 300 150]);
add_block('built-in/Inport', [s '/en'], 'OutDataTypeStr', 'boolean', 'Position', [20 100 50 114]);
add_block('built-in/Inport', [s '/count_old'], 'Position', [20 20 50 34]);
add_block('built-in/Constant', [s '/One'], 'Value', '1', 'Position', [20 50 50 70]);
add_block('built-in/Sum', [s '/Add'], 'Inputs', '++', 'Position', [90 20 120 60]);
add_block('built-in/Constant', [s '/Max'], 'Value', 'K_MAX', 'Position', [90 70 120 90]);
add_block('built-in/RelationalOperator', [s '/Lt'], 'Operator', '<', 'Position', [150 30 180 60]);
add_block('built-in/Switch', [s '/Limit'], 'Criteria', 'u2 ~= 0', 'Position', [220 20 250 80]);
add_block('built-in/Constant', [s '/Zero'], 'Value', '0', 'Position', [220 140 250 160]);
add_block('built-in/Switch', [s '/Run'], 'Criteria', 'u2 ~= 0', 'Position', [300 70 330 150]);
add_block('built-in/Outport', [s '/count'], 'Position', [380 105 410 119]);
add_line(s, 'count_old/1', 'Add/1');
add_line(s, 'One/1', 'Add/2');
add_line(s, 'count_old/1', 'Lt/1');
add_line(s, 'Max/1', 'Lt/2');
add_line(s, 'Add/1', 'Limit/1');
add_line(s, 'Lt/1', 'Limit/2');
add_line(s, 'Max/1', 'Limit/3');
add_line(s, 'Limit/1', 'Run/1');
add_line(s, 'en/1', 'Run/2');
add_line(s, 'Zero/1', 'Run/3');
add_line(s, 'Run/1', 'count/1');
end

function local_make_typed(lib)
% x and y inherit their type. The sum requires equal input types, so assuming
% double for x fails with a data type mismatch.
s = [lib '/Typed'];
local_subsystem(s, [500 50 600 150]);
add_block('built-in/Inport', [s '/x'], 'Position', [20 20 50 34]);
add_block('built-in/Constant', [s '/C'], 'Value', '1', 'OutDataTypeStr', 'uint16', ...
    'Position', [20 60 50 80]);
add_block('built-in/Sum', [s '/Add'], 'Inputs', '++', 'InputSameDT', 'on', ...
    'OutDataTypeStr', 'Inherit: Same as first input', 'Position', [100 20 130 80]);
add_block('built-in/Switch', [s '/Sw'], 'Criteria', 'u2 >= Threshold', 'Threshold', '5', ...
    'Position', [180 20 210 100]);
add_block('built-in/Outport', [s '/y'], 'Position', [260 53 290 67]);
add_line(s, 'x/1', 'Add/1');
add_line(s, 'C/1', 'Add/2');
add_line(s, 'Add/1', 'Sw/1');
add_line(s, 'x/1', 'Sw/2');
add_line(s, 'x/1', 'Sw/3');
add_line(s, 'Sw/1', 'y/1');
end

function file = local_make_caller(lib, libFile, work)
mdl = 'mutsc_main';
if bdIsLoaded(mdl)
    close_system(mdl, 0);
end
load_system(libFile);
new_system(mdl);
load_system(mdl);
set_param(mdl, 'SolverType', 'Fixed-step', 'Solver', 'FixedStepDiscrete', 'FixedStep', '0.01');
add_block('built-in/Inport', [mdl '/src'], 'OutDataTypeStr', 'uint16', 'SampleTime', '0.01', ...
    'Position', [20 50 50 64]);
add_block([lib '/Typed'], [mdl '/Use'], 'Position', [120 30 220 90]);
add_block('built-in/Outport', [mdl '/dst'], 'Position', [300 50 330 64]);
add_line(mdl, 'src/1', 'Use/1');
add_line(mdl, 'Use/1', 'dst/1');
file = fullfile(work, [mdl '.slx']);
save_system(mdl, file);
close_system(mdl, 0);
close_system(lib, 0);
end

function local_subsystem(path_, pos)
add_block('built-in/SubSystem', path_, 'Position', pos);
end

function local_make_chart(lib)
s = [lib '/StateSys'];
local_subsystem(s, [350 50 450 150]);
add_block('built-in/Inport', [s '/u'], 'Position', [20 40 50 54]);
add_block('built-in/Outport', [s '/y'], 'Position', [300 40 330 54]);
load_system('sflib');
add_block('sflib/Chart', [s '/Chart'], 'Position', [100 20 220 90]);
rt = sfroot;
ch = rt.find('-isa', 'Stateflow.Chart', 'Path', [s '/Chart']);
in = Stateflow.Data(ch);
in.Name = 'u';
in.Scope = 'Input';
out = Stateflow.Data(ch);
out.Name = 'y';
out.Scope = 'Output';
off = Stateflow.State(ch);
off.Position = [50 80 100 60];
off.LabelString = sprintf('Off\nentry: y = 0;');
on = Stateflow.State(ch);
on.Position = [250 80 100 60];
on.LabelString = sprintf('On\nentry: y = 1;');
t0 = Stateflow.Transition(ch);
t0.Destination = off;
t0.DestinationOClock = 0;
t0.SourceEndPoint = [100 30];
t1 = Stateflow.Transition(ch);
t1.Source = off;
t1.Destination = on;
t1.SourceOClock = 2;
t1.DestinationOClock = 10;
t1.LabelString = '[u > 5]';
t2 = Stateflow.Transition(ch);
t2.Source = on;
t2.Destination = off;
t2.SourceOClock = 8;
t2.DestinationOClock = 4;
t2.LabelString = '[u < 2]';
add_line(s, 'u/1', 'Chart/1');
add_line(s, 'Chart/1', 'y/1');
end
