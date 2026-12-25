function rows = mut_types(job, workDir)
%MUT_TYPES Read the data types of the target ports from a model that uses it.
% Inherited types are decided by the caller, so the caller is compiled and the
% resolved types are read. Nothing is saved. rows: type and warn result rows.

if isempty(job.caller)
    error('mut:job', 'job.txt needs caller for cmd types.');
end
[name, rows] = mut_load(job.caller);
cd(workDir);
if strcmp(get_param(name, 'BlockDiagramType'), 'library')
    error('mut:caller', '%s is a library. Choose the model that uses the block.', name);
end
inst = local_instances(name, job.block);
if isempty(inst)
    error('mut:caller', ['%s does not use %s through a library link. If it is inside a ' ...
        'referenced model, choose that model.'], name, job.block);
end

nIn = sum(strcmp({job.in.kind}, 'in') | strcmp({job.in.kind}, 'old'));
nOut = max([0 job.out.port]);
inT = cell(numel(inst), nIn);
outT = cell(numel(inst), nOut);
feval(name, [], [], [], 'compile');
try
    for k = 1:numel(inst)
        ph = get_param(inst{k}, 'PortHandles');
        if numel(ph.Inport) ~= nIn || numel(ph.Outport) ~= nOut
            error('mut:caller', '%s has %d inputs / %d outputs, the job has %d / %d.', ...
                inst{k}, numel(ph.Inport), numel(ph.Outport), nIn, nOut);
        end
        for i = 1:nIn
            inT{k, i} = local_type(ph.Inport(i));
        end
        for i = 1:nOut
            outT{k, i} = local_type(ph.Outport(i));
        end
    end
catch err
    feval(name, [], [], [], 'term');
    rethrow(err);
end
feval(name, [], [], [], 'term');

rows = [rows; local_rows('in', inT, inst)];
outRows = local_rows('out', outT, inst);
for i = 1:numel(outRows)
    r = outRows{i};
    if strcmp(r{1}, 'type')
        % the type of a whole bus is not useful: report single signals only
        k = find([job.out.port] == str2double(r{3}));
        if numel(k) ~= 1 || ~isempty(job.out(k).elem)
            continue
        end
        r{3} = sprintf('%d', job.out(k).num);
    end
    rows{end+1, 1} = r; %#ok<AGROW>
end
end

function rows = local_rows(kind, types, inst)
rows = {};
for i = 1:size(types, 2)
    u = unique(types(:, i));
    t = u{1};
    if numel(u) > 1
        % used with different types: the user has to choose
        t = '';
        for k = 1:numel(inst)
            rows{end+1, 1} = {'warn', sprintf('%s %d is %s at %s', kind, i, types{k, i}, inst{k})}; %#ok<AGROW>
        end
    end
    rows{end+1, 1} = {'type', kind, sprintf('%d', i), t}; %#ok<AGROW>
end
end

function inst = local_instances(name, block)
% Paths in the model that correspond to the library block.
inst = {};
if strncmp(block, [name '/'], numel(name) + 1)
    inst = {block};  % the target is in the chosen model itself
    return
end
links = find_system(name, 'LookUnderMasks', 'all', 'FollowLinks', 'on', 'LinkStatus', 'resolved');
for i = 1:numel(links)
    ref = get_param(links{i}, 'ReferenceBlock');
    n = numel(ref);
    if strcmp(block, ref)
        inst{end+1} = links{i}; %#ok<AGROW>
    elseif n > 0 && strncmp(block, [ref '/'], n + 1)
        inst{end+1} = [links{i} block(n+1:end)]; %#ok<AGROW>
    end
end
inst = unique(inst);
end

function t = local_type(port)
t = '';
try
    t = get_param(port, 'CompiledPortAliasedThruDataType');  % base type of an alias
catch
    % property not available
end
if isempty(t)
    t = get_param(port, 'CompiledPortDataType');
end
if isempty(t)
    t = '';
end
end
