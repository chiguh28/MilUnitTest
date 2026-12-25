# テスト用モデル

- `sample/`: 自作の見本。`now` が今回の版、`prev` が前の版
- `sample/patterns/`: 会社のモデルの作法に合わせた見本 `Sample_Lib.mdl`（`make_patterns.py` で作る。手で直さない）。P1=ロジックを直接並べる、P2=中にサブシステム3つ、P3=5階層。入力は接頭辞つき、出力はシグナルオブジェクトつきの信号を Bus Creator でまとめたもの。`Sample_Signal.sldd` は MATLAB で最初に開いたときにできる
- `downloaded/`: 公開モデル。他者の著作物なので Git に入れない。必要なら GitHub の次の場所から取って置く

| ファイル | 入手元 |
|---|---|
| quadcopter_library.slx | mathworks/Quadcopter-Drone-Model-Simscape `Libraries/` |
| Driver_Glider_Library.slx | mathworks/vehicle-modeling `VehicleModeling4p0/1_Simulink/` |
| AutopilotControlSystem.slx | mathworks/simulinkDroneReferenceApp `models/Autopilot/models/` |
| BEVController_Basic_refsub.mdl | mathworks/Simscape-Battery-Electric-Vehicle-Model `Components/BEVController/Model-Basic/` |
| Lib_Turbo_Shaft_TMATS.mdl | nasa/T-MATS `Trunk/TMATS_Library/` |
| JT9D_Model_Dyn.mdl | nasa/T-MATS `Trunk/TMATS_Examples/Example_JT9D/` |
