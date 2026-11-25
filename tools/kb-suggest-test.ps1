# Asks /api/kb/suggest with everyday phrasings (Iraqi dialect, few shared words with the article titles)
# and shows whether the expected article comes first. Run while the API is up (dotnet run, Development).
param(
    [string]$BaseUrl = "http://localhost:5192",
    [string]$Login = "admin",
    [string]$Password = "Admin@12345"
)

$ErrorActionPreference = "Stop"
$auth = Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/auth/login" -ContentType "application/json; charset=utf-8" `
    -Body ([Text.Encoding]::UTF8.GetBytes((@{ login = $Login; password = $Password } | ConvertTo-Json)))
$headers = @{ Authorization = "Bearer $($auth.accessToken)" }

$cases = @(
    @{ q = "الطابعة ما تطلع ورق والملفات واكفة";             expect = "الطابعة لا تطبع" },
    @{ q = "الورقة علكت جوه الطابعة";                       expect = "انحشار الورق" },
    @{ q = "ما اكدر افوت عالحاسبة نسيت الباسورد";            expect = "نسيت كلمة المرور" },
    @{ q = "النت مقطوع عندي بس والباقين شغال";              expect = "لا يوجد اتصال بالإنترنت" },
    @{ q = "الايميل ما يدز رسائل تبقى معلكة";               expect = "Outlook" },
    @{ q = "الجهاز ثقيل كلش وكل شي يعلك";                   expect = "الحاسبة بطيئة" },
    @{ q = "اجتني رسالة تكول حسابك راح ينغلق ادخل عالرابط"; expect = "رسالة مشبوهة" },
    @{ q = "البصمة مالتي ما انحسبت اليوم";                  expect = "الحضور والانصراف" },
    @{ q = "اشتغل من البيت وما يربط على شبكة الدائرة";       expect = "VPN" },
    @{ q = "شريت موبايل جديد وما توصلني رموز الدخول";       expect = "التحقق الثنائي" }
)

$pass = 0
foreach ($c in $cases) {
    $body = [Text.Encoding]::UTF8.GetBytes((@{ text = $c.q; take = 3 } | ConvertTo-Json))
    $hits = @(Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/kb/suggest" -Headers $headers `
        -ContentType "application/json; charset=utf-8" -Body $body)
    $top = if ($hits.Count -gt 0) { $hits[0].title } else { "(لا اقتراحات)" }
    $ok = $top -like "*$($c.expect)*"
    if ($ok) { $pass++ }
    Write-Host ("[{0}] {1}" -f ($(if ($ok) { "OK  " } else { "MISS" })), $c.q)
    Write-Host ("       -> {0}" -f $top)
}
Write-Host ""
Write-Host "Top-1 matches: $pass / $($cases.Count)"
