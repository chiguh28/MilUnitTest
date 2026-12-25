% PreLoadFcn of Sample_Lib: constants (M file). The signal objects are in
% Sample_Signal.sldd, which is created on the first load.
Sample_Param;
if exist(fullfile(pwd, 'Sample_Signal.sldd'), 'file') ~= 2
    Sample_MakeSignal(fullfile(pwd, 'Sample_Signal.sldd'));
end
