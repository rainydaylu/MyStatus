using System;
using System.Globalization;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
namespace MyStatus
{
    internal static class Lang
    {
        internal static readonly string[] Names={"跟随系统","简体中文","繁體中文","English","Français","Deutsch","日本語","한국어"};
        internal static int Index=1;
        static readonly Dictionary<string,string[]> Values=new Dictionary<string,string[]>();
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern int LCMapStringEx(string locale,uint flags,string input,int length,StringBuilder output,int max,IntPtr a,IntPtr b,IntPtr c);
        static Lang(){
            foreach(var row in Catalog.Split('\n')){
                var cols=row.TrimEnd('\r').Split('|');if(cols.Length==6)Values[cols[0]]=cols;
            }
        }
        internal static string T(string s)
        {
            if(s==null||Index==1)return s;
            int key=Index;
            if(key==0){
                string tag=CultureInfo.CurrentUICulture.Name;
                key=tag.StartsWith("zh")?(tag=="zh-CN"||tag=="zh-SG"?1:2):tag.StartsWith("fr")?4:tag.StartsWith("de")?5:tag.StartsWith("ja")?6:tag.StartsWith("ko")?7:3;
            }
            if(key==1)return s;
            if(key==2){
                var b=new StringBuilder(s.Length*2+1);
                if(LCMapStringEx("zh-CN",0x04000000,s,s.Length,b,b.Capacity,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)>0)return b.ToString();
                return s;
            }
            string[] values;
            if(!Values.TryGetValue(s,out values))return s;
            return values[key-2].Length>0?values[key-2]:values[1];
        }
        // Common labels from MyStatus DeckLocaleCatalog, plus Windows-specific terms.
        const string Catalog=@"1 分钟|1 min||||
1 小时|1 h||||
1 秒|1 s||||
2 秒|2 s||||
5 分钟|5 min||||
5 小时|5 h||||
5 秒|5 s||||
CPU 与 GPU|CPU & GPU|CPU et GPU|CPU und GPU|CPU と GPU|CPU 및 GPU
↑  上传|↑  Upload||||
↓  下载|↓  Download||||
三合一状态图标|Status icon|Icône d’état|Statussymbol|ステータス|상태 아이콘
上移|Move up|Déplacer vers le haut|Nach oben bewegen|上に移動|위로 이동
下移|Move down|Déplacer vers le bas|Nach unten bewegen|下に移動|아래로 이동
不可用|Unavailable|Indisponible|Nicht verfügbar|利用不可|사용할 수 없음
中|Medium|Moyen|Mittel|中|중
主面板显示开机时间|Show uptime||||
云母|Mica||||
亚克力|Acrylic||||
亮度|Brightness|Luminosité|Helligkeit|輝度|밝기
仅复制文本|Copy text only||||
任务栏|Taskbar|Barre des tâches|Taskleiste|タスクバー|작업 표시줄
悬浮球|Floating ball|Bulle flottante|Schwebende Kugel|フローティングボール|플로팅 볼
关闭悬浮球|Hide floating ball||||
悬浮球设置|Floating ball settings||||
设置|Settings|Paramètres|Einstellungen|設定|설정
传感器|Sensors|Capteurs|Sensoren|センサー|센서
你的桌面控制中心|Your desktop, together|Tout votre bureau au même endroit|Alles für deinen Schreibtisch|デスクトップをひとつに|데스크탑을 한곳에서
使用电池|On battery|Sur batterie|Im Batteriebetrieb|バッテリー駆動中|배터리 사용 중
偏好设置|Preferences|Réglages|Einstellungen|設定|설정
全部|All|Tout|Alle|すべて|전체
关|Off|Désactivé|Aus|オフ|끔
关闭|Off|Désactivé|Aus|オフ|끔
内存|Memory|Mémoire|Arbeitsspeicher|メモリ|메모리
写|W||||
写入|Write|Écriture|Schreiben|書き込み|쓰기
刷新|Refresh||||
刷新间隔|Refresh interval|Intervalle d’actualisation|Aktualisierungsintervall|更新間隔|새로 고침 간격
剪贴板|Clipboard|Presse-papiers|Zwischenablage|クリップボード|클립보드
剪贴板历史|Clipboard history||||
卡片大小|Card size|Taille de carte|Kartengröße|カードサイズ|카드 크기
卡片透明度|Card translucency|Transparence des cartes|Kartentransparenz|カードの透明度|카드 투명도
历史上限|History limit|Limite de l’historique|Verlaufslimit|履歴の上限|기록 한도
历史范围|History||||
取消置顶|Unpin|Désépingler|Lösen|固定を解除|고정 해제
取消静音|Unmute||||
启用悬浮球|Show floating ball||||
图片|Images|Images|Bilder|画像|이미지
在悬浮球显示|Show in floating ball||||
声音|Sound|Son|Ton|サウンド|사운드
复制|Copy|Copier|Kopieren|コピー|복사
外观|Appearance|Apparence|Erscheinungsbild|外観|모양
大|Large|Grand|Groß|大|대
存储设置|Storage settings||||
定位服务|Location||||
选择读数|Choose readings||||
实时读数|Readings||||
富文本|Rich text||||
小|Small|Petit|Klein|小|소
已关闭|Off|Désactivé|Aus|オフ|끔
已开启|On|Activé|Ein|オン|켬
已接通电源|On AC||||
已连接|Connected|Connecté|Verbunden|接続済み|연결됨
开启|On|Activé|Ein|オン|켬
开启剪贴板历史|Enable clipboard history||||
快捷键优先控制外接屏|Prefer external monitor||||
恢复外观|Reset style||||
打开 MyStatus|Open MyStatus||||
打开任务管理器|Task Manager||||
打开剪贴板|Open clipboard||||
打开发布页|Open releases||||
自动排列|Auto arrange|Réorganiser|Anordnen|自動整列|자동 정렬
拖动调整大小|Drag to resize|Glisser pour redimensionner|Größe ändern|ドラッグしてサイズ変更|드래그하여 크기 조정
拖动排序|Drag to reorder|Faire glisser pour trier|Zum Sortieren ziehen|ドラッグして並べ替え|드래그하여 순서 변경
排序|Arrange||||
排序   ‹|Arrange   ‹||||
排序   ›|Arrange   ›||||
插件|Plugins|Modules|Plug-ins|プラグイン|플러그인
搜索|Search|Rechercher|Suchen|検索|검색
文件|Files|Fichiers|Dateien|ファイル|파일
文本|Text|Texte|Text|テキスト|텍스트
无线网络设置|Wi-Fi settings||||
显示|Display|Affichage|Anzeige|表示|표시
显示器|Display|Affichage|Anzeige|表示|표시
显示组合状态图标|Show combined status||||
显示设置|Display settings||||
未开启|Off|Désactivé|Aus|オフ|끔
未检测到设备|No device||||
未连接|Offline||||
权限|Permissions|Autorisations|Berechtigungen|権限|권한
查看详情|Show details||||
栏目|Sections||||
启用|Enable|Activer|Ein|有効|켜기
停用|Disable|Désactiver|Aus|無効|끄기
实时预览|Live preview|Aperçu|Vorschau|プレビュー|미리보기
在主面板显示|Show on panel||||
栏目位置|Position||||
校准方式|Calibration method||||
校准进度|Calibration||||
检查 GitHub 更新|Check for updates||||
正在检测|Detecting||||
正在记录|Active||||
浅色|Light|Clair|Hell|ライト|라이트
深色|Dark|Sombre|Dunkel|ダーク|다크
清空未置顶|Clear unpinned||||
清除记录|Clear history||||
片段|Snippets||||
版本与更新|Version & updates|Mises à jour|Updates|バージョンと更新|업데이트
现在|Now||||
玻璃效果|Frosted appearance|Verre dépoli|Milchglas|すりガラス|반투명 유리
电池|Battery|Batterie|Batterie|バッテリー|배터리
电池状态|Battery|Batterie|Batterie|バッテリー|배터리
电脑开启时间|Uptime|Durée de fonctionnement|Laufzeit|稼働時間|가동 시간
电量记录|Battery history||||
界面|Interface|Interface|Oberfläche|インターフェイス|인터페이스
界面语言|Interface language|Langue de l’interface|Oberflächensprache|表示言語|인터페이스 언어
登录时启动|Launch at login|Ouvrir à la connexion|Bei Anmeldung öffnen|ログイン時に起動|로그인 시 실행
磁盘|Disk||||
窗口大小|Window size|Taille des fenêtres|Fenstergröße|ウインドウサイズ|창 크기
简易|Simple||||
精准|Per app||||
系统|System|Système|System|システム|시스템
系统设置|System settings||||
系统音量合成器|Volume mixer||||
紧凑程度|Spacing|Espacement|Abstände|間隔|간격
纯色|Solid||||
编辑控制|Edit controls||||
网络|Network|Réseau|Netzwerk|ネットワーク|네트워크
网络设置|Network settings||||
置顶|Pinned||||
背景材质|Material||||
背景深度|Background depth|Profondeur de l’arrière-plan|Hintergrundtiefe|背景の深さ|배경 깊이
背景透明度|Translucency||||
节电模式与电源设置|Power settings||||
蓝牙|Bluetooth|Bluetooth|Bluetooth|Bluetooth|Bluetooth
蓝牙与无线设备|Bluetooth and wireless||||
表格|Tables||||
记录电量并校准 App 能耗|Learn battery usage||||
访问权限|Permissions|Autorisations|Berechtigungen|権限|권한
详情中显示占用最高的应用|Show top apps||||
详细设置|Detailed settings||||
语言设置|Language settings||||
读|R||||
读取|Read|Lecture|Lesen|読み込み|읽기
跟随系统|System default|Langue du système|Systemsprache|システムに従う|시스템 언어 따르기
输入法|Input source|Source de saisie|Eingabequelle|入力ソース|입력 소스
输入法与语言设置|Typing settings||||
输入设备|Input device||||
输入音量|Input volume||||
输出设备|Output device||||
返回|Back||||
退出 MyStatus|Quit MyStatus|Quitter MyStatus|MyStatus beenden|MyStatus を終了|MyStatus 종료
选项|Options|Options|Optionen|オプション|옵션
通用|General|Général|Allgemein|一般|일반
配对与管理设备|Manage devices||||
重新检测|Detect again||||
链接|Links|Liens|Links|リンク|링크
键盘快捷键|Keyboard shortcuts||||
隐私设置|Privacy||||
隐藏子智能体线程|Hide subagents||||
静音|Mute||||
音量|Volume|Volume|Lautstärke|音量|음량
预览面板|Preview panel|Aperçu du panneau|Panelvorschau|パネルをプレビュー|패널 미리보기
颜色|Colors|Couleurs|Farben|カラー|색상
鼠标光晕|Pointer glow|Halo du pointeur|Zeigerlicht|ポインタの光彩|포인터 빛 효과";
    }
}
