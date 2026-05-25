using Android.App;
using Android.Content;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using AndroidX.AppCompat.App;

namespace AppReward
{
    [Activity(Label = "سانیار", MainLauncher = true)]
    public class LoginActivity : AppCompatActivity
    {
        private const string TAG = "LOGIN_FLOW";
        private const string ApiBaseUrl = "https://pnartl.ir/epi";

        private EditText etMobile;
        private EditText etPassword;
        private View passwordLayout;
        private Button btnContinue;
        private View progressOverlay;

        private bool passwordMode = false;
        private string normalizedMobile = "";

        private static readonly HttpClient http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        protected override async void OnCreate(Bundle savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            Log.Debug(TAG, "[OnCreate] Activity started");

            if (await SessionManager.IsLoggedInAsync(this))
            {
                Log.Debug(TAG, "[OnCreate] User is already logged in → MainActivity");
                StartActivity(new Intent(this, typeof(MainActivity)));
                Finish();
                return;
            }

            SetContentView(Resource.Layout.activity_login);

            etMobile = FindViewById<EditText>(Resource.Id.etNationalCode);
            passwordLayout = FindViewById(Resource.Id.passwordLayout);
            etPassword = FindViewById<EditText>(Resource.Id.etPassword);
            btnContinue = FindViewById<Button>(Resource.Id.btnContinue);
            progressOverlay = FindViewById(Resource.Id.progressOverlay);

            if (passwordLayout != null)
                passwordLayout.Visibility = ViewStates.Gone;

            Log.Debug(TAG, "[OnCreate] UI initialized");

            btnContinue.Click += async (s, e) => await OnContinueClicked();
        }

        private async Task OnContinueClicked()
        {
            var mobileInput = (etMobile.Text ?? "").Trim();
            Log.Debug(TAG, $"[OnContinueClicked] Raw mobile input = {mobileInput}");

            if (!IsValidMobile(mobileInput))
            {
                Toast.MakeText(this, "شماره موبایل معتبر نیست.", ToastLength.Short).Show();
                Log.Error(TAG, "[OnContinueClicked] INVALID_MOBILE");
                return;
            }

            normalizedMobile = NormalizeMobile(mobileInput);
            Log.Debug(TAG, $"[OnContinueClicked] Normalized = {normalizedMobile}, mode= {(passwordMode ? "PASSWORD" : "OTP")}");

            if (!passwordMode)
            {
                await CheckUserAndDecide();
            }
            else
            {
                var pass = (etPassword.Text ?? "").Trim();
                Log.Debug(TAG, $"[OnContinueClicked] Password length = {pass.Length}");

                if (pass.Length < 6)
                {
                    Toast.MakeText(this, "رمز عبور حداقل ۶ کاراکتر باشد.", ToastLength.Short).Show();
                    return;
                }

                await LoginWithPassword(normalizedMobile, pass);
            }
        }

        private async Task CheckUserAndDecide()
        {
            try
            {
                ShowLoading(true);

                Log.Debug(TAG, $"[CHECK] Calling /check for mobile={normalizedMobile}");

                var res = await PostJson<ApiResponse>($"{ApiBaseUrl}/check", new { mobile = normalizedMobile });

                Log.Debug(TAG, $"[CHECK] Response = {JsonConvert.SerializeObject(res)}");

                if (res == null || !res.ok)
                {
                    Log.Error(TAG, "[CHECK] Server returned ERROR");
                    Toast.MakeText(this, "خطا در بررسی کاربر.", ToastLength.Short).Show();
                    return;
                }

                bool exists = res.exists ?? false;
                bool hasPassword = res.hasPassword ?? false;

                Log.Debug(TAG, $"[CHECK] exists={exists}, hasPassword={hasPassword}");

                if (exists && hasPassword)
                {
                    passwordMode = true;

                    if (passwordLayout != null)
                        passwordLayout.Visibility = ViewStates.Visible;

                    btnContinue.Text = "ورود";
                    etPassword?.RequestFocus();

                    Toast.MakeText(this, "رمز عبور را وارد کنید.", ToastLength.Short).Show();

                    Log.Debug(TAG, "[CHECK] Switched to PASSWORD MODE");
                }
                else
                {
                    Log.Debug(TAG, "[CHECK] User must verify by OTP → OpenOtpFlow()");
                    OpenOtpFlow();
                }
            }
            catch (Exception ex)
            {
                Log.Error(TAG, "[CHECK] Exception: " + ex);
                Toast.MakeText(this, "خطا در ارتباط با سرور: " + ex.Message, ToastLength.Short).Show();
            }
            finally
            {
                ShowLoading(false);
            }
        }

        // --------------------------------------------------------------------
        //  🔥🔥🔥 اصلاح کامل بخش OTP اینجاست 🔥🔥🔥
        // --------------------------------------------------------------------
        private void OpenOtpFlow()
        {
            Log.Debug(TAG, "[OTP_FLOW] Opening OtpBottomSheet");

            var otpSheet = new OtpBottomSheet(normalizedMobile, ApiBaseUrl);

            // ✅ async Lambda اضافه شد (مهم!)
            otpSheet.Verified += async (sessionToken, userId) =>
            {
                Log.Debug(TAG, $"[OTP_FLOW] OTP_VERIFIED session={sessionToken}, userId={userId}");

                // ✅ چک کردن اینکه userId واقعاً مقدار داره
                if (string.IsNullOrEmpty(userId) || userId == "null")
                {
                    Log.Error(TAG, "[OTP_FLOW] ❌ userId is NULL or invalid!");
                    Toast.MakeText(this, "خطا در دریافت شناسه کاربر از سرور", ToastLength.Long).Show();
                    return; // متوقف می‌شه
                }

                // ✅ ذخیره با await (خیلی مهم!)
                SessionManager.SaveUserId(this, userId);
                await SessionManager.SaveSessionAsync(this, sessionToken); // حتماً باید await باشه
                SessionManager.SaveMobile(this, normalizedMobile);

                Log.Debug(TAG, "[OTP_FLOW] ✅ UserId and Session saved successfully");

                RunOnUiThread(() =>
                {
                    Log.Debug(TAG, "[OTP_FLOW] Opening SetPasswordBottomSheet");

                    var passSheet = new SetPasswordBottomSheet(
                        sessionToken,
                        ApiBaseUrl
                    );

                    passSheet.Completed += async (newSession) =>  // ✅ async اضافه شد
                    {
                        Log.Debug(TAG, $"[SET_PASSWORD] Completed session={newSession}");

                        RunOnUiThread(async () =>
                        {
                            // ✅ await اضافه شد
                            await SessionManager.SaveSessionAsync(this, newSession);

                            // ✅ لاگ تستی اضافه شد (برای اطمینان)
                            var savedUserId = SessionManager.GetUserId(this);
                            Log.Debug(TAG, $"[SET_PASSWORD] Saved UserId check: {savedUserId}");

                            StartActivity(new Intent(this, typeof(MainActivity)));
                            Finish();
                        });
                    };

                    passSheet.Show(SupportFragmentManager, "SET_PASSWORD_SHEET");
                });
            };

            otpSheet.Show(SupportFragmentManager, "OTP_SHEET");
        }
        // --------------------------------------------------------------------

        private async Task LoginWithPassword(string mobile, string password)
        {
            Log.Debug(TAG, "--------------------------------------------");
            Log.Debug(TAG, "[LOGIN_FLOW] 🔥 LoginWithPassword STARTED");
            Log.Debug(TAG, $"[LOGIN_FLOW] Input mobile={mobile}, passLength={password.Length}");
            Log.Debug(TAG, "--------------------------------------------");

            try
            {
                ShowLoading(true);

                // 1. ارسال درخواست لاگین
                Log.Debug(TAG, $"[LOGIN_API] → POST /login (mobile={mobile})");

                var res = await PostJson<ApiResponse>($"{ApiBaseUrl}/login", new { mobile, password });

                // 2. بررسی خام JSON
                Log.Debug(TAG, $"[LOGIN_API] Raw JSON Parsed = {JsonConvert.SerializeObject(res)}");

                // 3. کنترل خطا از سرور
                if (res == null)
                {
                    Log.Error(TAG, "[LOGIN_API] ERROR: Response NULL → JSON parsing failed");
                    Toast.MakeText(this, "پاسخ نامعتبر از سرور.", ToastLength.Short).Show();
                    return;
                }

                if (!res.ok)
                {
                    Log.Error(TAG, $"[LOGIN_API] ERROR FLAG FROM SERVER: {res.error}");

                    if (res.error == "PASSWORD_WRONG")
                        Toast.MakeText(this, "رمز عبور اشتباه است.", ToastLength.Short).Show();
                    else if (res.error == "USER_NOT_FOUND")
                        Toast.MakeText(this, "کاربر پیدا نشد.", ToastLength.Short).Show();
                    else
                        Toast.MakeText(this, "ورود ناموفق.", ToastLength.Short).Show();

                    return;
                }

                // 4. بررسی sessionToken
                Log.Debug(TAG, $"[LOGIN_API] sessionToken = {res.sessionToken}");

                if (string.IsNullOrEmpty(res.sessionToken))
                {
                    Log.Error(TAG, "[LOGIN_API] ❌ sessionToken IS NULL OR EMPTY → CANNOT CONTINUE");
                    Toast.MakeText(this, "توکن جلسه از سرور دریافت نشد.", ToastLength.Short).Show();
                    return;
                }

                await SessionManager.SaveSessionAsync(this, res.sessionToken);
                Log.Debug(TAG, "[SESSION] ✔ sessionToken saved");

                // 5. بررسی user_id
                Log.Debug(TAG, $"[LOGIN_API] userId RECEIVED = {res.userId}");

                if (string.IsNullOrEmpty(res.userId))
                {
                    Log.Error(TAG, "[LOGIN_FLOW] ❌ userId IS NULL → this is the CORE PROBLEM!");
                    Toast.MakeText(this, "شناسه کاربر از سرور دریافت نشد.", ToastLength.Short).Show();

                    // اینجا همان نقطه‌ای است که مشکل داشتی
                }
                else
                {
                    SessionManager.SaveUserId(this, res.userId);
                    Log.Debug(TAG, $"[SESSION] ✔ userId saved = {res.userId}");
                }

                // 6. شماره موبایل
                SessionManager.SaveMobile(this, mobile);
                Log.Debug(TAG, $"[SESSION] ✔ Mobile saved = {mobile}");

                // 7. بررسی اعتبار SessionManager
                var check = await SessionManager.IsLoggedInAsync(this);
                Log.Debug(TAG, $"[SESSION] 🔍 IsLoggedInAsync() returned = {check}");

                if (!check)
                {
                    Log.Error(TAG, "❌ AFTER SAVING, IsLoggedInAsync STILL FALSE → session/userId storage FAILED");
                }

                // 8. انتقال به MainActivity
                Log.Debug(TAG, "[LOGIN_FLOW] ✔ SUCCESS → Opening MainActivity");

                StartActivity(new Intent(this, typeof(MainActivity)));
                Finish();
            }
            catch (Exception ex)
            {
                Log.Error(TAG, $"[LOGIN_FLOW] EXCEPTION: {ex}");
                Toast.MakeText(this, $"خطا: {ex.Message}", ToastLength.Short).Show();
            }
            finally
            {
                ShowLoading(false);
                Log.Debug(TAG, "[LOGIN_FLOW] END ------------------------------------------------");
            }
        }

        private async Task<T> PostJson<T>(string url, object body) where T : class
        {
            var json = JsonConvert.SerializeObject(body);
            Log.Debug(TAG, $"[HTTP] POST {url} body={json}");

            var content = new StringContent(json, Encoding.UTF8, "application/json");
            var httpRes = await http.PostAsync(url, content);

            var respText = await httpRes.Content.ReadAsStringAsync();
            Log.Debug(TAG, $"[HTTP] RESPONSE: {respText}");

            try
            {
                return JsonConvert.DeserializeObject<T>(respText);
            }
            catch
            {
                Log.Error(TAG, "[HTTP] JSON_DESERIALIZE_FAILED");
                return null;
            }
        }

        private void ShowLoading(bool show)
        {
            if (progressOverlay == null) return;
            progressOverlay.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
        }

        private bool IsValidMobile(string input)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(input, @"^09\d{9}$")
                || System.Text.RegularExpressions.Regex.IsMatch(input, @"^9\d{9}$");
        }

        private string NormalizeMobile(string input)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(input, @"^9\d{9}$"))
                return "0" + input;

            return input;
        }

        private class ApiResponse
        {
            public bool ok { get; set; }
            public bool? exists { get; set; }
            public bool? hasPassword { get; set; }
            public string error { get; set; }
            public string sessionToken { get; set; }
            public string expiresAt { get; set; }
            [JsonProperty("user_id")]
            public string userId { get; set; }
        }
    }
}
