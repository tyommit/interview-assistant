using System;
using System.Collections.Generic;

namespace Interview {
#if !PORTABLE_DESKTOP
internal sealed partial class MainView {
 bool english=EntryPoint.DefaultEnglish;
 readonly Func<bool> keyAvailable;
 string L(string ru,string en){return english?en:ru;}
 string Notice {get{return L("Звук Zoom и включённые повторы передаются в OpenAI. Нужно согласие участников. Расходуются API-кредиты.",
  "Zoom audio and enabled voice repeats go to OpenAI. Get everyone's consent. API charges apply.");}}
 string Placeholder {get{return L("Откройте встречу в Zoom и нажмите «Начать Zoom». Для проверки без звонка нажмите «Тест GPT».",
  "Join a meeting in Zoom and click Start Zoom. To try a synthetic question without a meeting, click Test GPT.");}}
 string PausedText {get{return L("Пауза. Звук не передаётся.","Paused. No audio is being sent.");}}
 string ConnectingText {get{return L("Подключение к GPT…","Connecting to GPT…");}}
 void PinCaption(){
  Btn("Pin").Content=L("Поверх окон","Always on top")+(w.Topmost?"  ✓":"");
 }
 void ApplyLanguage(){
  if(mode!=Mode.Idle)return;
  w.Language=System.Windows.Markup.XmlLanguage.GetLanguage(english?"en-US":"ru-RU");
  Btn("Language").Content=L("English","Русский");
  Btn("Language").ToolTip=L("Переключить интерфейс и ответы на английский до начала сеанса.",
   "Switch the interface and answers to Russian before starting a session.");
  PinCaption();
  Btn("Clear").Content=L("Очистить","Clear");
  Btn("MicOff").Content=L("Выкл","Off");
  Btn("MicKey").Content=L("Удерживать F3","Hold F3");
  Btn("MicAuto").Content=L("Авто","Auto");
  Label("VoiceLabel").Text=L("Мой голос → OpenAI","My voice → OpenAI");
  Btn("Test").Content=L("Тест GPT","Test GPT");
  Btn("Pin").ToolTip=L("Закрепить или открепить окно","Keep this window on top or unpin it");
  Btn("Smaller").ToolTip=L("Уменьшить шрифт","Decrease text size");
  Btn("Larger").ToolTip=L("Увеличить шрифт","Increase text size");
  Btn("Min").ToolTip=L("Свернуть","Minimize");
  Btn("Exit").ToolTip=L("Остановить и закрыть","Stop and close");
  Btn("Filter").ToolTip=L("Нажмите, чтобы сменить режим для следующей реплики без перезапуска","Switch the filter for the next question without restarting");
  Btn("Clear").ToolTip=L("Убрать текст с экрана","Clear the text on screen");
  Btn("MicOff").ToolTip=L("Слушать только Zoom. Отменить текущую запись микрофона.","Listen to Zoom only. Cancel the current microphone recording.");
  Btn("MicKey").ToolTip=L("После начала прослушивания удерживайте F3 и повторите вопрос. Когда отпустите клавишу, фраза уйдёт в OpenAI.","While listening, hold F3 to repeat the question. Release F3 to send your voice to OpenAI.");
  Btn("MicAuto").ToolTip=L("После реплики Zoom микрофон может включиться до получения ответа. Если подсказки нет, одна ваша фраза может уйти в OpenAI, даже при выключенном микрофоне в Zoom.","The microphone may turn on before the answer arrives. If there is no answer, one phrase can go to OpenAI even when muted in Zoom.");
  Btn("Start").ToolTip=L("Начать или закончить прослушивание Zoom","Start or stop listening to Zoom");
  Btn("Test").ToolTip=L("Отправить в OpenAI один синтетический вопрос без звука Zoom","Send one synthetic question to OpenAI without capturing Zoom audio");
  Btn("Model").ToolTip=L("Переключить между основной моделью и Mini","Switch between the main model and Mini");
  DetailMode(expanded);
  FilterMode(allQuestions);
  Controls();
  IdleVoiceHint();
  Status(L("Остановлено","Stopped"),"#8EA6C0");
  bool configured=keyAvailable();
  info.Text=configured?Notice:L("Ключ API не найден в профиле Windows. Сначала выполните настройку ключа.",
   "No API key found in this Windows profile. Run the setup script first.");
  info.Foreground=Color(configured?"#A8BBD1":"#FFB9A6");
  // Existing model text stays in its original language and is never sent again.
  if(!hasAnswer)Blank(false);
  else qTitle.Text=isTest?L("ТЕСТОВЫЙ ВОПРОС","TEST QUESTION"):L("ВОПРОС","QUESTION");
 }

 string Message(string original){return SessionMessages.Translate(original,english);}
}
#endif

internal static class SessionMessages {
 static readonly string[] englishOpenings={"Direct answer:","I would say:","I'd say:"};
 static readonly string[] openings={"Прямой ответ:","Я бы сказал так:"};
 // Text callbacks contain cumulative drafts. Hold only a possible opening,
 // then render the body without modifying the model's conversation history.
 internal static string DisplayBody(string raw,bool final,bool english){
  if(string.IsNullOrEmpty(raw))return raw;
  foreach(var opening in english?englishOpenings:openings){
   if(!final&&opening.StartsWith(raw,StringComparison.OrdinalIgnoreCase))return null;
   if(raw.Length<=opening.Length||!raw.StartsWith(opening,StringComparison.OrdinalIgnoreCase)
    ||!char.IsWhiteSpace(raw[opening.Length]))continue;
   // Remove one separator or the label's own line, never an identifier or code indentation.
   int i=opening.Length;
   while(i<raw.Length&&(raw[i]==' '||raw[i]=='\t'))i++;
   int start=opening.Length+1;
   if(i<raw.Length&&(raw[i]=='\r'||raw[i]=='\n')){
    start=i+1;
    if(raw[i]=='\r'&&start<raw.Length&&raw[start]=='\n')start++;
   }
   var body=raw.Substring(start);
   return string.IsNullOrWhiteSpace(body)?(final?raw:null):body;
  }
  return raw;
 }

 // Translate only messages owned by the program, after the original state
 // has driven the session logic. Never run model answers through this table.
 static readonly Dictionary<string,string> messages=new Dictionary<string,string>(StringComparer.Ordinal){
  {"Слышу речь","Speech detected"},
  {"Обрабатываю","Processing"},
  {"Слушаю Zoom","Listening to Zoom"},
  {"Готовлю тест","Preparing test"},
  {"Проверка","Testing"},
  {"Подключаюсь","Connecting"},
  {"Тестовый вопрос","Test question"},
  {"Подключаю звук Zoom","Connecting Zoom audio"},
  {"GPT получил вопрос. Готовлю ответ…","GPT received the question. Preparing an answer…"},
  {"Ответ готов. Слушаю следующую реплику.","Answer ready. Listening for the next question."},
  {"Ответ уже показан. Слушаю дальше.","Answer already shown. Still listening."},
  {"GPT не завершил ответ. Повторите вопрос.","GPT did not finish the answer. Please repeat the question."},
  {"Вопрос оборвался. Жду продолжение…","The question was cut off. Please continue…"},
  {"Фильтр пропустил реплику. Слушаю дальше.","The filter skipped this remark. Still listening."},
  {"GPT не различил вопрос. Скажите его ещё раз.","GPT could not make out the question. Please repeat it."},
  {"Вопрос неясен. Продолжите или повторите его.","The question is unclear. Continue or repeat it."},
  {"Не удалось разобрать формат ответа GPT. Повторите вопрос.","Could not read the GPT response. Please repeat the question."},
  {VoiceRepeat.BusyPress,"F3 ignored during upload. Press F3 again"},
  {"Запись отменена. Повторите с F3 без других клавиш","Canceled. Try F3 without other keys"},
  {"Открываю микрофон…","Opening microphone…"},
  {"Слушаю один повтор","Listening for one repeat"},
  {"Говорите, затем отпустите F3","Speak, then release F3"},
  {"Лимит 8 с. Повторите короче","8 s limit. Try a shorter phrase"},
  {"Нет речи. Удерживайте F3","No speech. Hold F3 to try again"},
  {"Микрофон недоступен. Проверьте вход","Microphone unavailable. Check input"},
  {"Нет подтверждения отпускания F3. Повторите","F3 release not confirmed. Try again"},
  {"Фраза слишком короткая. Повторите с F3","Too short. Try again with F3"},
  {"Повтор отправлен в OpenAI","Voice repeat sent to OpenAI"},
  {"Повтор устарел. Слушаю дальше.","Voice repeat expired. Still listening."},
  {"Дождитесь ответа на предыдущий повтор","Wait for the previous answer"},
  {"Для теста нужен русский голос Windows. Звук Zoom от него не зависит.","The test needs a Russian Windows voice. Zoom audio works without it."},
  {"Windows прервала синтез тестового вопроса.","Windows stopped synthesizing the test question."},
  {"Тест не получил ответ. Проверьте подключение и доступ к модели.","No test response. Check your connection and model access."},
  {"Тестовый вопрос пропущен. Повторите проверку.","Test question skipped. Try the test again."},
  {"Zoom закрыт. Откройте встречу и запустите прослушивание снова.","Zoom closed. Join the meeting and start listening again."},
  {"Запустите Zoom Workplace для Windows. Веб-версия не поддерживается.","Start Zoom Workplace for Windows. Browser meetings are not supported."},
  {"Ключ не найден. Откройте приложение в профиле Windows, где был сохранён ключ.","No API key found. Use the Windows profile where you saved the key."},
  {"Проверьте баланс и лимит API для выбранной организации.","Check the API balance and spending limit for your organization."},
  {"Доступ к OpenAI отклонён. Проверьте ключ и права на выбранную модель.","OpenAI denied access. Check the key and permissions for this model."},
  {"Истёк срок действия сеанса OpenAI. Подключитесь заново.","The OpenAI session expired. Reconnect to continue."},
  {"Лимит запросов OpenAI (429). Повторите попытку позже.","OpenAI rate limit reached (429). Try again later."},
  {"Временная ошибка сервера OpenAI. Повторите попытку позже.","Temporary OpenAI server error. Try again later."},
  {"OpenAI отклонил запрос. Проверьте настройки и доступ к модели.","OpenAI rejected the request. Check your settings and model access."},
  {"Слишком большой ответ сервера.","The server response was too large."},
  {"Нет подтверждения сеанса от OpenAI.","OpenAI did not confirm the session."},
  {"Текстовый режим не подтверждён.","Text mode was not confirmed."}
 };
 internal static string Translate(string original,bool english){
  if(!english||string.IsNullOrEmpty(original))return original;
  string translated;
  if(messages.TryGetValue(original,out translated))return translated;
  const string server="Временная ошибка сервера OpenAI (";
  if(original.StartsWith(server,StringComparison.Ordinal)){
   int end=original.IndexOf(')',server.Length);
   if(end>server.Length)return "Temporary OpenAI server error ("+original.Substring(server.Length,end-server.Length)+"). Try again later.";
  }
  return original;
 }
}
}
