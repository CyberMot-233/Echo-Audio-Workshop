using System.Collections.Generic;

namespace Echo;

internal sealed record StudioField(string Key, string Label, string Group, string DefaultValue, string Hint);

internal static class StudioCatalog
{
    // These are editable KV3 examples, not assertions about engine defaults.
    // Never bulk-insert this list: some controls are exclusive to a particular event type.
    public static IReadOnlyList<StudioField> All { get; } = Build();

    static IReadOnlyList<StudioField> Build()
    {
        const string Origin = "[ 0.0, 0.0, 0.0 ]";
        const string Rising = "[ [ 0.0, 0.0, 0.0, 0.0, 2.0, 3.0 ], [ 1.0, 1.0, 0.0, 0.0, 2.0, 3.0 ] ]";
        const string Falling = "[ [ 0.0, 1.0, 0.0, 0.0, 2.0, 3.0 ], [ 1.0, 0.0, 0.0, 0.0, 2.0, 3.0 ] ]";
        const string Distance = "[ [ 0.0, 1.0, 0.0, 0.0, 2.0, 3.0 ], [ 900.0, 0.0, 0.0, 0.0, 2.0, 3.0 ] ]";
        const string Speed = "[ [ 0.0, 0.0, 0.0, 0.0, 2.0, 3.0 ], [ 250.0, 1.0, 0.0, 0.0, 2.0, 3.0 ] ]";
        const string Clip = "[ \"sounds/custom/example.vsnd\" ]";
        var items = new List<StudioField>(149);
        string group = "事件";
        void Add(string key, string label, string value, string hint) => items.Add(new(key,label,group,value,hint));

        Add("type", "事件类型", "\"csgo_mega\"", "空间音效选 csgo_mega，非定位音乐选 csgo_music。切换后检查音轨键名。");
        Add("base", "继承模板", "\"amb.base\"", "填写已定义的模板事件名；同名本地字段会覆盖继承值。");
        Add("value", "输入值", "1.0", "供读取 value 的事件或输入节点使用，含义由所在模板决定。");
        Add("vsnd_duration", "音频时长", "1.0", "以秒计。通常由资源编译器计算，换音频后需重新编译。");
        Add("_auto_calc_vnsd_duration_", "自动计算时长", "true", "参考编辑器的辅助标记，键名保留原拼写；不代表引擎已计算出时长。");
        Add("metadata", "元数据标签", "[ \"custom\" ]", "以字符串列表保存分类信息，每个标签各占一项。");

        group = "音源";
        Add("vsnd_files_track_01", "空间音轨 01", Clip, "用于 csgo_mega。替换为项目中从 sounds/ 开始、以 .vsnd 结尾的路径。");
        Add("vsnd_files", "音乐文件", Clip, "用于 csgo_music。引用 .vsnd 资源名，可填写多个候选文件。");
        Add("vsnd_selection_type", "音源选择方式", "\"round_robin\"", "轮换使用 round_robin，按权重抽取使用 random_weighted。");
        Add("vsnd_weights", "音源权重", "[ 1.0 ]", "按候选文件顺序填写权重；使用加权随机时至少一项应大于零。");
        Add("preload_vsnds", "预加载音源", "false", "让音源提前准备，适合短促且经常触发的声音。");
        Add("randomize_start_time", "随机起播位置", "false", "让相同环境循环错开播放；需要对齐画面时关闭。");
        Add("vsnd_pause_with_game", "跟随游戏暂停", "true", "控制暂停游戏时是否一并暂停该音频。");

        group = "播放";
        Add("volume", "音量倍率", "1.0", "1 为原始音量；调高后留意多个声源同时播放时的峰值。");
        Add("volume_random_min", "音量随机下限", "0.0", "每次触发叠加的最小音量偏移；负值可以减弱声音。");
        Add("volume_random_max", "音量随机上限", "0.0", "与随机下限成对设置；两端均为零时不改变音量。");
        Add("pitch", "音高倍率", "1.0", "保持原速用 1；倍率升高通常同时缩短播放时长。");
        Add("pitch_random_min", "音高随机下限", "0.0", "随机音高偏移的下界，避免与基础音高相加后低于零。");
        Add("pitch_random_max", "音高随机上限", "0.0", "随机音高偏移的上界；少量变化可减轻重复感。");
        Add("delay", "起播延迟", "0.0", "触发后等待的秒数；立即播放填零。");
        Add("priority", "声音优先级", "1.0", "同时存在多个声音时，用此值参与播放优先级判断。");
        Add("ducking_bypass", "绕过音量压低", "0.0", "数值开关：1.0 表示忽略混音侧的自动压低。");
        Add("is_ui_sound", "界面音效", "false", "标记菜单或交互提示音，场景声源通常保持关闭。");
        Add("voice_culling_threshold", "声部剔除阈值", "0.0", "控制较弱声部的剔除门槛；测试时留意远处听感。");
        Add("suppression_enable", "启用声音抑制", "false", "启用事件栈支持的抑制处理，搭配音量和衰减倍率使用。");
        Add("suppression_volume_multiplier", "抑制音量倍率", "1.0", "抑制状态下对音量施加的乘数，1 表示不改变。");
        Add("suppression_falloff_multiplier", "抑制衰减倍率", "1.0", "抑制生效时调整距离衰减强度。");

        group = "淡入淡出";
        Add("use_fadetime_volume_mapping_curve", "启用淡出曲线", "false", "使用淡出计时驱动音量，需同时提供曲线节点。");
        Add("fadetime_volume_mapping_curve", "淡出音量曲线", Falling, "前两列是淡出时间和音量倍率；末端为零时完全静音。");
        Add("volume_fade_out_input_max", "淡出输入上界", "1.0", "淡出映射所接受的最大输入值。");
        Add("volume_fade_initial_input_min", "起始输入下界", "0.0", "初始音量映射的输入区间起点。");
        Add("volume_fade_initial_input_max", "起始输入上界", "1.0", "初始音量映射的输入区间终点，需大于输入下界。");
        Add("volume_fade_initial_input_map_min", "起始输出下界", "0.0", "初始输入位于下界时对应的输出倍率。");
        Add("volume_fade_initial_input_map_max", "起始输出上界", "1.0", "初始输入位于上界时对应的输出倍率。");

        group = "空间定位";
        Add("position", "声源坐标", Origin, "按 X、Y、Z 填写三维坐标。固定在地图上时使用世界坐标。");
        Add("position_offset", "坐标偏移", Origin, "相对声源原点增加的三轴偏移量。");
        Add("position_offset_relative", "相对偏移", "false", "按参考对象的局部方向解释坐标偏移。");
        Add("use_world_position", "使用世界坐标", "false", "设为真时使用固定的地图位置，配合 position 设置。");
        Add("position_relative_to_player", "相对玩家定位", "false", "让参考点跟随玩家，适合环绕玩家的随机环境声。");
        Add("use_entity_position_if_local_player", "本地玩家用实体位置", "false", "当发声者是本地玩家时仍按实体位置发声。");
        Add("use_uiposition", "启用界面位置", "false", "选择界面音效的位置输入，配合 uiposition 使用。");
        Add("uiposition", "界面位置", Origin, "填写界面声源的三分量位置，不用于地图世界坐标。");
        Add("use_ambient_entity_position", "跟随环境实体", "false", "使用指定环境实体作为位置来源。");
        Add("ambient_entity_name", "环境实体名", "\"ambient_anchor\"", "填写 Hammer 中作为声源锚点的实体名称。");
        Add("randomize_position_min_radius", "随机位置内径", "0.0", "随机发声点距参考中心的最小半径，单位为地图单位。");
        Add("randomize_position_max_radius", "随机位置外径", "500.0", "随机发声点距参考中心的最大半径，不小于内径。");
        Add("randomize_position_hemisphere", "半球内随机", "false", "将随机发声位置限制在半球范围内。");
        Add("distance_multiplier", "距离倍率", "1.0", "在距离计算中缩放听者与声源之间的间距。");
        Add("broadcast_distance_override", "广播距离覆盖", "0.0", "为广播范围单独指定距离；与音量衰减曲线分开检查。");
        Add("display_broadcast", "显示广播范围", "false", "按事件栈支持情况显示广播距离相关信息。");

        group = "距离曲线";
        Add("use_distance_volume_mapping_curve", "启用距离衰减", "true", "通过距离曲线决定音量随距离的变化。");
        Add("distance_volume_mapping_curve", "距离与音量", Distance, "第一列为距离，第二列为音量倍率。节点按距离递增，每行六个数值。");
        Add("use_distance_unfiltered_stereo_mapping_curve", "启用距离立体声曲线", "false", "按距离调整未经滤波的立体声占比。");
        Add("distance_unfiltered_stereo_mapping_curve", "距离与立体声", Distance, "横轴为距离，纵轴为保留的未滤波立体声比例。");
        Add("use_distance_pitch_mapping_curve", "启用距离音高曲线", "false", "按声源距离改变播放音高。");
        Add("distance_pitch_mapping_curve", "距离与音高", "[ [ 0.0, 1.0, 0.0, 0.0, 2.0, 3.0 ], [ 900.0, 0.95, 0.0, 0.0, 2.0, 3.0 ] ]", "横轴为距离，纵轴为音高倍率，建议保持正值。");

        group = "时间曲线";
        Add("use_time_volume_mapping_curve", "启用时间音量曲线", "false", "按起播后的时间自动调整音量。");
        Add("time_volume_mapping_curve", "时间与音量", Rising, "控制从起播开始的音量走势，示例为一秒淡入。");
        Add("use_time_unfiltered_stereo_mapping_curve", "启用时间立体声曲线", "false", "按播放时间改变直通立体声比例。");
        Add("time_unfiltered_stereo_mapping_curve", "时间与立体声", Rising, "第一列为时间，第二列为未滤波立体声比例。");

        group = "运动与撞击";
        Add("use_doppler", "启用多普勒效应", "false", "根据声源与听者的相对运动改变音高。");
        Add("doppler_factor", "多普勒强度", "1.0", "调整相对运动导致的变调程度。");
        Add("doppler_factor_receding", "远离时的变调强度", "1.0", "单独设置声源逐渐远离时的多普勒倍率。");
        Add("velocity_magnitude", "速度大小", "0.0", "向速度相关的曲线提供标量速度输入。");
        Add("use_velocity_volume_curve", "启用速度音量曲线", "false", "让运动速度影响音量。");
        Add("velocity_volume_curve", "速度与音量", Speed, "第一列为速度大小，第二列为音量倍率。");
        Add("velocity_volume_seek_speed", "音量追随速度", "1.0", "控制音量向速度曲线目标值靠近的快慢。");
        Add("use_velocity_eq", "速度均衡器", "false", "启用由运动速度驱动的频段调整。");
        Add("impact_speed_input", "撞击速度", "0.0", "输入此次接触或撞击的速度大小。");
        Add("use_impact_speed_input_volume_mapping_curve", "启用撞击音量曲线", "false", "用撞击速度控制接触音效的响度。");
        Add("impact_speed_input_volume_mapping_curve", "撞击与音量", Speed, "横轴为撞击速度，纵轴为对应音量倍率。");

        group = "遮挡与混响";
        Add("occlusion", "启用遮挡", "true", "让墙体等障碍物影响声音传播，需在游戏内验证。");
        Add("occlusion_intensity", "遮挡强度", "1.0", "调整障碍物造成的声音变化，零表示不施加该影响。");
        Add("occlusion_frequency_scale", "遮挡频率倍率", "1.0", "缩放遮挡滤波使用的频率参数。");
        Add("occlusion_interval", "遮挡检查间隔", "0.1", "两次遮挡计算之间的秒数；动态场景可适当缩短。");
        Add("occlusion_path_curve", "遮挡路径曲线", Rising, "调整传播路径输入与遮挡处理量之间的关系。");
        Add("use_baked_occlusion", "使用预计算遮挡", "false", "地图提供相应预计算数据时再启用。");
        Add("distance_effect_mix", "距离效果混合", "1.0", "控制距离相关效果在最终声音中的占比。");
        Add("reverb_wet", "混响湿声", "0.5", "调整送入混响处理的声音比例。");
        Add("reverb_source_wet", "声源端湿声", "0.5", "单独控制声源所在空间的混响贡献。");
        Add("restrict_source_reverb", "限制声源混响", "false", "限制来自发声位置的混响，避免空间效果叠加过重。");
        Add("source_soundscape", "声源环境方案", "\"custom.outdoors\"", "指定音源关联的声景名称，替换成项目中的有效方案。");

        group = "空间处理";
        Add("dsp_preset", "DSP 预设", "\"reverb_22_outsideOpen\"", "填写已有的空间效果预设名，例如室外开阔区域。");
        Add("override_dsp_preset", "覆盖 DSP 预设", "false", "启用后使用本事件指定的空间处理预设。");
        Add("dsp_blend", "DSP 混合比例", "1.0", "调整处理信号与原声的混合比例。");
        Add("dsp_bypass", "绕过 DSP", "0.0", "数值开关：1.0 表示跳过 DSP 处理。");

        group = "子事件";
        Add("enable_child_events", "启用子事件", "false", "允许触发子事件列表中的声音。");
        Add("soundevent_01", "子事件 01", "\"custom.child\"", "引用项目内已有的声音事件名；多个名称可用字符串数组。");
        Add("set_child_position", "传递声源位置", "false", "让子事件继承父事件位置，独立放置时关闭。");

        group = "重复触发";
        Add("enable_retrigger", "允许再次触发", "false", "按设定间隔重新触发声音，适合不定时出现的环境音。");
        Add("retrigger_interval_min", "最短触发间隔", "1.0", "相邻两次播放之间的最短等待秒数。");
        Add("retrigger_interval_max", "最长触发间隔", "5.0", "最长等待秒数；与最短值相同可设为固定间隔。");
        Add("retrigger_radius", "重复触发半径", "900.0", "限定允许再次触发的距离范围。");
        Add("retrigger_count", "重复触发次数", "1.0", "设置重新触发次数，请使用整数值。");
        Add("retrigger_keepalive_override", "重复触发保活时间", "1.0", "等待下一次触发时，覆盖事件维持活动状态的时长。");

        group = "并发与互斥";
        Add("instance_limit", "同时播放上限", "4.0", "限制此事件可同时存在的实例数，使用正整数值。");
        Add("self_destruct_time", "自动销毁时间", "5.0", "事件运行指定秒数后回收实例。");
        Add("stop_at_time", "定时停止", "5.0", "在指定时间停止播放，长循环使用时检查停止点。");
        Add("block_matching_events", "拦截同名事件", "false", "在限定条件内阻止相同事件重复开始。");
        Add("block_match_entity", "仅匹配同一实体", "false", "将同名事件的拦截范围缩小到同一个发声实体。");
        Add("block_duration", "同名拦截时长", "0.1", "同名事件受限的秒数，用于过滤连续触发。");
        Add("block_distance", "同名拦截距离", "100.0", "在此距离内检查是否存在重复事件。");
        Add("block_other", "拦截指定事件", "false", "按事件名称限制另一种声音的播放。");
        Add("block_other_name", "被拦截事件名", "\"custom.other\"", "填写需要互斥的另一个声音事件名。");
        Add("block_other_duration", "指定事件拦截时长", "0.1", "针对目标事件的拦截持续秒数。");
        Add("block_other_distance", "指定事件拦截距离", "100.0", "限定对另一事件生效的距离范围。");
        Add("voice_fade_out_time", "声部淡出时间", "0.1", "单个声部结束时的淡出秒数。");
        Add("voice_looped_culling_update_time", "循环剔除检查间隔", "0.25", "循环声部重新评估剔除条件的时间间隔。");

        group = "混音";
        Add("mixgroup", "混音组", "\"World\"", "将声音送入已有混音组；环境音也可使用 Amb_Common。");
        Add("mixlayer_name", "混音层名称", "\"\"", "指定参与该事件混音的层名称。");
        Add("set_mixlayer_layer", "目标混音层", "\"\"", "填写需要调节混合量的目标层名称。");
        Add("set_mixlayer_amount_enable", "设置混音层强度", "false", "允许本事件改变目标混音层的混合量。");
        Add("time_mixlayer_amount_curve", "混音层时间曲线", Rising, "随时间调整目标混音层强度，每行六个数值。");
        Add("use_volume_convar", "启用音量变量", "false", "让指定的控制台变量参与音量计算。");
        Add("volume_convar", "音量变量名", "\"snd_musicvolume\"", "填写有效音量变量名，示例使用游戏音乐音量。");

        group = "音乐同步";
        Add("loop_track", "循环音轨", "false", "控制支持循环的音乐音轨。环境 WAV 的循环点仍需单独检查。");
        Add("should_queue_track", "音轨排队", "false", "将音乐加入播放队列，等待切换时机。");
        Add("update_track_syncpoint_index", "更新同步点索引", "false", "在音轨推进时更新当前同步点编号。");
        Add("sync_action_to_startround", "同步到回合开始", "0", "整数开关：设为 1 时按回合开始时机同步操作。");
        for(int i=1;i<=3;i++)
        {
            string index=i.ToString("D2",System.Globalization.CultureInfo.InvariantCulture);
            Add("startpoint_"+index, $"片段 {index} 起点", "0.0", $"第 {i} 个音乐片段从此时间开始，单位为秒。");
            Add("endpoint_"+index, $"片段 {index} 终点", "8.0", $"第 {i} 个音乐片段的结束时间，应晚于对应起点。");
            Add("restart_startpoint_"+index, $"片段 {index} 重播点", "0.0", $"第 {i} 个音乐片段再次开始时跳转到此处。");
            Add("syncpoints_"+index, $"片段 {index} 同步点", "[ 0.0, 2.0, 4.0, 6.0 ]", $"按时间顺序列出第 {i} 个音乐片段可供同步的节点。");
        }
        Add("use_mode_music_volume", "使用模式音乐音量", "false", "按当前游戏模式的音乐音量设置播放。");
        Add("priority_override", "覆盖音乐优先级", "false", "允许当前音乐覆盖既有的优先级选择。");
        Add("skip_if_muted", "静音时跳过", "false", "相关音量静音时不启动此段音乐。");
        Add("join_non_mvp_group", "加入非 MVP 组", "false", "将此音轨归入非 MVP 音乐的控制组。");
        Add("test_mvp_block", "检查 MVP 拦截", "false", "在播放前检查 MVP 音乐相关的互斥条件。");
        Add("check_for_classic_deathcam", "检查经典死亡镜头", "false", "让播放逻辑检查经典模式的死亡镜头状态。");
        Add("block_won_lost", "拦截胜负音乐", "false", "在当前音乐逻辑中限制胜负提示音乐的启动。");

        group = "音乐停止";
        Add("stop_selection_music", "停止选择界面音乐", "false", "触发时结束选择界面的背景音乐。");
        Add("stop_all_non_music", "停止非音乐声音", "false", "请求停止非音乐声部，可能影响其他正在播放的声音。");
        Add("stop_music", "停止音乐", "false", "请求停止当前音乐；一般场景声源保持关闭。");
        Add("stop_match_end", "停止比赛结束音乐", "false", "结束比赛结算阶段的音乐。");
        Add("stop_loading", "停止加载音乐", "false", "进入场景后结束加载阶段的音乐。");
        Add("stop_start_round", "停止回合开场音乐", "false", "结束本回合开场时播放的音乐。");
        Add("stop_tensec_count", "停止倒计时音乐", "false", "结束最后十秒的倒计时音乐。");
        Add("stop_bomb_planted", "停止目标安放音乐", "false", "结束目标安放阶段的提示音乐。");
        Add("stop_got_hostage", "停止人质目标音乐", "false", "结束人质目标触发的提示音乐。");
        Add("stop_music_except_mvp", "停止非 MVP 音乐", "false", "请求结束其他音乐并保留 MVP 音轨。");
        Add("stop_won_mvp", "停止 MVP 音乐", "false", "结束获得 MVP 时播放的音乐。");
        return items.AsReadOnly();
    }
}
