function mut_main(jobFile)
%MUT_MAIN Entry point. Reads job.txt, runs generate/run, writes result.txt.
% See PROTOCOL.md. Never throws: failures are reported as 'error' rows.
% Target: MATLAB R2015a.

jobDir = fileparts(jobFile);
if isempty(jobDir)
    jobDir = pwd;
    jobFile = fullfile(jobDir, jobFile);
end
resFile = fullfile(jobDir, 'result.txt');
progFile = fullfile(jobDir, 'progress.txt');
if exist(resFile, 'file') == 2
    delete(resFile);
end

rows = {};
errText = '';
workDir = tempname;
state.dir = pwd;
state.path = path;
state.diagrams = {};
state.workDir = workDir;
state.libDir = '';
state.callerDir = '';
cleaner = onCleanup(@() local_cleanup(state));

try
    state.diagrams = find_system('type', 'block_diagram');
    job = local_read_job(jobFile);
    job.jobDir = jobDir;
    job.progFile = progFile;
    state.libDir = fileparts(job.lib);
    state.callerDir = fileparts(job.caller);
    % re-arm the cleanup with the complete state
    delete_cleanup(cleaner);
    cleaner = onCleanup(@() local_cleanup(state));

    [ok, msg] = mkdir(workDir);
    if ~ok
        error('mut:workdir', 'Cannot create work folder: %s', msg);
    end

    local_progress(progFile, ['load ' job.lib]);
    [libName, loadRows] = mut_load(job.lib);
    rows = [rows; loadRows];
    cd(workDir);

    switch job.cmd
        case 'generate'
            rows = [rows; mut_generate(job, libName, workDir)];
        case 'types'
            rows = [rows; mut_types(job, workDir)];
        case 'run'
            rows = [rows; mut_run(job, libName, workDir)];
        otherwise
            error('mut:cmd', 'Unknown cmd: %s', job.cmd);
    end
    local_progress(progFile, 'done');
catch err
    errText = local_report(err);
end

if isempty(errText)
    head = {{'status', 'ok'}};
else
    head = {{'status', 'error'}; {'error', errText}};
end
head = [head; {{'version', version}}];
try
    local_write(resFile, [head; rows]);
catch err
    fprintf(2, 'mut_main: cannot write %s: %s\n', resFile, err.message);
end
delete_cleanup(cleaner);
end

function delete_cleanup(c)
% Deleting an onCleanup object runs its task immediately.
delete(c);
end

function local_cleanup(state)
% Close only diagrams that this call opened, without saving.
try
    evalin('base', 'clear mut_ext');
catch
end
try
    cd(state.dir);
catch
end
if ~isempty(state.diagrams) || ~isempty(state.libDir)
    try
        now_ = find_system('type', 'block_diagram');
        added = setdiff(now_, state.diagrams);
        % harness first, then libraries
        isH = strncmp(added, 'mut_h', 5);
        added = [added(isH); added(~isH)];
        for i = 1:numel(added)
            try
                name = added{i};
                file = get_param(name, 'FileName');
                if strncmp(name, 'mut_h', 5) || local_under(file, state.libDir) ...
                        || local_under(file, state.callerDir) ...
                        || local_under(file, state.workDir)
                    try
                        feval(name, [], [], [], 'term');
                    catch
                        % not in compiled state
                    end
                    close_system(name, 0);
                end
            catch e
                fprintf(2, 'mut_main cleanup: %s\n', e.message);
            end
        end
    catch e
        fprintf(2, 'mut_main cleanup: %s\n', e.message);
    end
end
try
    path(state.path);
catch
end
if exist(state.workDir, 'dir') == 7
    [ok, msg] = rmdir(state.workDir, 's');
    if ~ok
        fprintf(2, 'mut_main cleanup: %s\n', msg);
    end
end
end

function tf = local_under(file, folder)
tf = ~isempty(folder) && ~isempty(file) && strncmpi(file, [folder filesep], numel(folder) + 1);
end

function job = local_read_job(file)
fid = fopen(file, 'r', 'n', 'UTF-8');
if fid < 0
    error('mut:job', 'Cannot open job file: %s', file);
end
txt = fread(fid, inf, '*char')';
fclose(fid);
if ~isempty(txt) && txt(1) == char(65279)
    txt = txt(2:end);
end

job = struct('cmd', '', 'lib', '', 'block', '', 'caller', '', 'ts', NaN, 'maxtime', 300, 'cov', true);
job.in = struct('num', {}, 'name', {}, 'kind', {}, 'type', {}, 'min', {}, ...
    'max', {}, 'init', {}, 'fb', {});
job.out = struct('num', {}, 'name', {}, 'port', {}, 'elem', {});
job.cases = struct('no', {}, 'n', {});
job.u = struct('no', {}, 'in', {}, 'values', {});

lines = regexp(txt, '\r?\n', 'split');
for i = 1:numel(lines)
    if isempty(lines{i})
        continue
    end
    f = regexp(lines{i}, '\t', 'split');
    for k = 1:numel(f)
        f{k} = local_unescape(f{k});
    end
    switch f{1}
        case {'cmd', 'lib', 'block', 'caller'}
            local_need(f, 2);
            job.(f{1}) = f{2};
        case {'ts', 'maxtime'}
            local_need(f, 2);
            job.(f{1}) = str2double(f{2});
        case 'cov'
            local_need(f, 2);
            job.cov = strcmp(strtrim(f{2}), '1');
        case 'in'
            local_need(f, 4);
            f(end+1:9) = {''};
            fb = str2double(f{9});
            if isnan(fb)
                fb = 0;
            end
            job.in(end+1) = struct('num', str2double(f{2}), 'name', f{3}, ...
                'kind', f{4}, 'type', strtrim(f{5}), 'min', strtrim(f{6}), ...
                'max', strtrim(f{7}), 'init', strtrim(f{8}), 'fb', fb);
        case 'out'
            local_need(f, 2);
            f(end+1:5) = {''};
            port = str2double(f{4});
            if isnan(port)
                port = str2double(f{2});
            end
            job.out(end+1) = struct('num', str2double(f{2}), 'name', f{3}, ...
                'port', port, 'elem', f{5});
        case 'case'
            local_need(f, 3);
            job.cases(end+1) = struct('no', str2double(f{2}), 'n', str2double(f{3}));
        case 'u'
            local_need(f, 4);
            v = sscanf(f{4}, '%f')';
            if numel(v) ~= numel(regexp(strtrim(f{4}), '\s+', 'split'))
                error('mut:job', 'Bad number list in u row: %s', f{4});
            end
            job.u(end+1) = struct('no', str2double(f{2}), 'in', str2double(f{3}), 'values', v);
        otherwise
            % unknown keys are ignored
    end
end

if isempty(job.lib) || isempty(job.block) || isempty(job.cmd)
    error('mut:job', 'job.txt needs cmd, lib and block.');
end
if ~(job.ts > 0) && ~strcmp(job.cmd, 'types')
    error('mut:job', 'job.txt needs ts > 0.');
end
if ~(job.maxtime > 0)
    job.maxtime = 300;
end
end

function local_need(f, n)
if numel(f) < n
    error('mut:job', 'Too few fields in job row: %s', f{1});
end
end

function s = local_unescape(s)
if isempty(strfind(s, '\'))
    return
end
out = '';
i = 1;
while i <= numel(s)
    if s(i) == '\' && i < numel(s)
        switch s(i+1)
            case 'n'
                out(end+1) = char(10); %#ok<AGROW>
            case 't'
                out(end+1) = char(9); %#ok<AGROW>
            otherwise
                out(end+1) = s(i+1); %#ok<AGROW>
        end
        i = i + 2;
    else
        out(end+1) = s(i); %#ok<AGROW>
        i = i + 1;
    end
end
s = out;
end

function s = local_escape(s)
s = strrep(s, '\', '\\');
s = strrep(s, char(13), '');
s = strrep(s, char(10), '\n');
s = strrep(s, char(9), '\t');
end

function local_write(file, rows)
fid = fopen(file, 'w', 'n', 'UTF-8');
if fid < 0
    error('mut:result', 'Cannot open result file: %s', file);
end
closer = onCleanup(@() fclose(fid));
for i = 1:numel(rows)
    f = rows{i};
    for k = 1:numel(f)
        f{k} = local_escape(f{k});
    end
    line = f{1};
    for k = 2:numel(f)
        line = [line char(9) f{k}]; %#ok<AGROW>
    end
    fprintf(fid, '%s\n', line);
end
end

function local_progress(file, msg)
fid = fopen(file, 'a', 'n', 'UTF-8');
if fid >= 0
    fprintf(fid, '%s\n', local_escape(msg));
    fclose(fid);
end
end

function s = local_report(err)
try
    s = getReport(err, 'basic', 'hyperlinks', 'off');
catch
    s = err.message;
end
if ~isempty(err.identifier)
    s = [s char(10) 'identifier: ' err.identifier];
end
if ~isempty(err.stack)
    s = sprintf('%s\nat %s line %d', s, err.stack(1).name, err.stack(1).line);
end
for i = 1:numel(err.cause)
    s = [s char(10) 'cause: ' local_report(err.cause{i})]; %#ok<AGROW>
end
end
