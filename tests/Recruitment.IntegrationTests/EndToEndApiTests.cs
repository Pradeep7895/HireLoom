using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Recruitment.Application.DTOs;
using Recruitment.Domain.Enums;
using Xunit;

namespace Recruitment.IntegrationTests;

public class EndToEndApiTests : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly ApiWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public EndToEndApiTests()
    {
        _factory = new ApiWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task HealthAndSwagger_ReturnOk()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health")).StatusCode);
        // Swagger is enabled only in Development; verify it returns 200 there.
        using var devFactory = _factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        using var devClient = devFactory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await devClient.GetAsync("/swagger/v1/swagger.json")).StatusCode);
    }

    [Fact]
    public async Task AuthAndRbac_EnforcePoliciesCorrectly()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/candidate")).StatusCode);

        // Register candidate
        var regRes = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("cand1", "Password123!", "Candidate One", "cand1@test.local"));
        Assert.Equal(HttpStatusCode.OK, regRes.StatusCode);
        var candAuth = await regRes.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        Assert.NotNull(candAuth);
        Assert.Contains("Candidate", candAuth!.Roles);

        // Duplicate username -> 409
        var dupRes = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("cand1", "Password123!", "Dup", "dup@test.local"));
        Assert.Equal(HttpStatusCode.Conflict, dupRes.StatusCode);

        // Candidate forbidden on recruiter & admin endpoints
        using var candClient = _factory.CreateClient();
        candClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", candAuth.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/candidate")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await candClient.GetAsync("/api/candidate/me")).StatusCode);

        // Admin login & staff creation
        var adminAuth = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);

        var recRes = await adminClient.PostAsJsonAsync("/api/auth/staff",
            new CreateStaffAccountRequestDto("rec1", "Password123!", "Recruiter One", "rec1@test.local", new[] { "Recruiter" }));
        Assert.Equal(HttpStatusCode.OK, recRes.StatusCode);
        var recAuth = await recRes.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);

        // Recruiter blocked from admin audit endpoint
        using var recClient = _factory.CreateClient();
        recClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", recAuth!.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await recClient.GetAsync("/api/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/audit")).StatusCode);
    }

    [Fact]
    public async Task FullPipeline_StringEnumsErrorHandlingAndFallbackTracking()
    {
        var adminAuth = await LoginAsync(_client, "admin", "Admin@12345");
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);

        // Error handling: empty JD -> 400, missing job evaluate -> 404, bad file -> 400
        var badJd = await _client.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto { Title = "", RawText = "" });
        Assert.Equal(HttpStatusCode.BadRequest, badJd.StatusCode);

        var missingEval = await _client.PostAsJsonAsync("/api/matching/evaluate",
            new EvaluateCandidatesRequestDto { JobDescriptionId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, missingEval.StatusCode);

        using var badForm = new MultipartFormDataContent();
        badForm.Add(new ByteArrayContent(new byte[] { 1, 2, 3 }), "file", "photo.png");
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync("/api/resume/upload", badForm)).StatusCode);

        // Upload real PDF + TXT resumes
        using var pdfForm = new MultipartFormDataContent();
        pdfForm.Add(new ByteArrayContent(BuildMinimalPdf("Priya Nair C# ASP.NET Core SQL Azure Docker")), "file", "priya.pdf");
        var pdfUploadRes = await _client.PostAsync("/api/resume/upload", pdfForm);
        Assert.Equal(HttpStatusCode.OK, pdfUploadRes.StatusCode);
        var pdfUploadRaw = await pdfUploadRes.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Embedded\"", pdfUploadRaw); // string enum verification!

        using var txtForm = new MultipartFormDataContent();
        txtForm.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("Rohan Das\nReact, CSS")), "file", "rohan.txt");
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync("/api/resume/upload", txtForm)).StatusCode);

        // Create JD
        var jdRes = await _client.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto
        {
            Title = "Senior .NET Backend Engineer",
            Department = "Platform",
            MinYearsExperience = 4,
            RawText = "Build distributed microservices in C# and ASP.NET Core on Azure.",
            RequiredSkills = new() { "C#", "ASP.NET Core", "SQL", "Azure" },
            PreferredSkills = new() { "Docker" }
        });
        Assert.Equal(HttpStatusCode.Created, jdRes.StatusCode);
        var jd = await jdRes.Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions);

        // Evaluate (live stub — no fallback)
        _factory.SimulateCorruptInterviewJson = false;
        var evalRes = await _client.PostAsJsonAsync("/api/matching/evaluate",
            new EvaluateCandidatesRequestDto { JobDescriptionId = jd!.Id, InterviewShortlistSize = 1 });
        Assert.Equal(HttpStatusCode.OK, evalRes.StatusCode);
        var evalRaw = await evalRes.Content.ReadAsStringAsync();
        Assert.Contains("\"recommendation\":\"StrongShortlist\"", evalRaw); // string enum verification!
        Assert.Contains("\"type\":\"Technical\"", evalRaw);

        var eval = JsonSerializer.Deserialize<RecruitmentEvaluationResultDto>(evalRaw, JsonOptions);
        Assert.NotNull(eval);
        Assert.False(eval!.UsedAiFallback);
        Assert.Empty(eval.FallbackAgents);
        Assert.Equal("Priya Nair", eval.Ranking.Candidates[0].CandidateName);
        Assert.True(eval.Ranking.ReviewerApproved);

        // Evaluate again with corrupt InterviewAgent JSON — verify accurate fallback tracking!
        _factory.SimulateCorruptInterviewJson = true;
        var fbRes = await _client.PostAsJsonAsync("/api/matching/evaluate",
            new EvaluateCandidatesRequestDto { JobDescriptionId = jd.Id, InterviewShortlistSize = 1 });
        var fb = await fbRes.Content.ReadFromJsonAsync<RecruitmentEvaluationResultDto>(JsonOptions);
        Assert.True(fb!.UsedAiFallback);
        Assert.Contains("InterviewAgent", fb.FallbackAgents);

        // Readback endpoints
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/matching/job/{jd.Id}/evaluations")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/ranking/job/{jd.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/interview/job/{jd.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/audit?count=50")).StatusCode);
    }

    [Fact]
    public async Task CandidateProfileQuickWins_EnrichedDtoMatchesAndResumeDownload()
    {
        // Admin creates two jobs (1 great match, 1 weak match)
        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        await adminClient.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto
        {
            Title = "Frontend UI Developer",
            Department = "Design",
            MinYearsExperience = 2,
            RawText = "React and CSS",
            RequiredSkills = new() { "React", "CSS" }
        });

        await adminClient.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto
        {
            Title = "Senior .NET Backend Engineer",
            Department = "Platform",
            MinYearsExperience = 4,
            RawText = "C#, ASP.NET Core, SQL, Azure, Docker",
            RequiredSkills = new() { "C#", "ASP.NET Core", "SQL", "Azure" },
            PreferredSkills = new() { "Docker" }
        });

        // Register candidate #1 (no resume yet -> matches return hasProfile=false)
        var c1Reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("quick_cand1", "Password123!", "Quick Cand", "q1@test.local"));
        var c1Auth = await c1Reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var c1Client = _factory.CreateClient();
        c1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", c1Auth!.Token);

        var preMatches = await c1Client.GetFromJsonAsync<List<JobMatchPreviewDto>>("/api/jobdescription/matches", JsonOptions);
        Assert.Equal(2, preMatches!.Count);
        Assert.All(preMatches, m => Assert.False(m.HasProfile));

        // Candidate #1 uploads resume -> check enriched /api/candidate/me
        using var resumeForm = new MultipartFormDataContent();
        resumeForm.Add(new ByteArrayContent(BuildMinimalPdf("Priya Nair C# ASP.NET Core SQL Azure Docker")), "file", "priya_cv.pdf");
        var uploadRes = await c1Client.PostAsync("/api/resume/upload", resumeForm);
        Assert.Equal(HttpStatusCode.OK, uploadRes.StatusCode);
        var upload = await uploadRes.Content.ReadFromJsonAsync<ResumeUploadResultDto>(JsonOptions);

        var me = await c1Client.GetFromJsonAsync<CandidateDto>("/api/candidate/me", JsonOptions);
        Assert.NotNull(me);
        Assert.Equal("Priya Nair", me!.FullName);
        Assert.Equal(upload!.ResumeId, me.LatestResumeId);
        Assert.Equal("priya_cv.pdf", me.LatestResumeFileName);
        Assert.NotNull(me.Completeness);
        Assert.True(me.Completeness!.Score > 0);
        Assert.Equal(5, me.SkillDetails.Count);

        // Matches now return sorted descending by FitScore!
        var postMatches = await c1Client.GetFromJsonAsync<List<JobMatchPreviewDto>>("/api/jobdescription/matches", JsonOptions);
        Assert.True(postMatches![0].HasProfile);
        Assert.Equal("Senior .NET Backend Engineer", postMatches[0].Job.Title);
        Assert.Equal(100.0, postMatches[0].FitScore);
        Assert.Equal(RecommendationLevel.StrongShortlist, postMatches[0].Recommendation);
        Assert.Equal(5, postMatches[0].MatchedSkills.Count);
        Assert.Empty(postMatches[0].MissingRequiredSkills);

        // Recruiter detail endpoint GET /api/candidate/{id}
        var detailRes = await adminClient.GetAsync($"/api/candidate/{me.Id}");
        Assert.Equal(HttpStatusCode.OK, detailRes.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/candidate/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c1Client.GetAsync($"/api/candidate/{me.Id}")).StatusCode);

        // Resume download authorization: owner OK, recruiter OK, other candidate FORBIDDEN, unknown 404
        var ownerDl = await c1Client.GetAsync($"/api/resume/{upload.ResumeId}/download");
        Assert.Equal(HttpStatusCode.OK, ownerDl.StatusCode);
        Assert.Equal("application/pdf", ownerDl.Content.Headers.ContentType?.MediaType);
        Assert.True((await ownerDl.Content.ReadAsByteArrayAsync()).Length > 50);

        var recDl = await adminClient.GetAsync($"/api/resume/{upload.ResumeId}/download");
        Assert.Equal(HttpStatusCode.OK, recDl.StatusCode);

        var c2Reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("quick_cand2", "Password123!", "Other Cand", "q2@test.local"));
        var c2Auth = await c2Reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var c2Client = _factory.CreateClient();
        c2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", c2Auth!.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await c2Client.GetAsync($"/api/resume/{upload.ResumeId}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/resume/{Guid.NewGuid()}/download")).StatusCode);
    }

    [Fact]
    public async Task ModernInteractiveFeatures_EndToEnd()
    {
        // Admin creates a job
        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        var jdRes = await adminClient.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto
        {
            Title = "Cloud Platform Engineer",
            Department = "Platform",
            MinYearsExperience = 4,
            RawText = "C#, ASP.NET Core, SQL, Azure, Kubernetes",
            RequiredSkills = new() { "C#", "ASP.NET Core", "SQL", "Azure" },
            PreferredSkills = new() { "Kubernetes" }
        });
        var jd = await jdRes.Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions);

        // Candidate registers and uploads Resume v1, then v2 (same CandidateId, 2 versions!)
        var reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("modern_cand", "Password123!", "Modern Cand", "m@test.local"));
        var auth = await reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var candClient = _factory.CreateClient();
        candClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);

        using var f1 = new MultipartFormDataContent();
        f1.Add(new ByteArrayContent(BuildMinimalPdf("Priya v1 C# ASP.NET Core")), "file", "v1.pdf");
        var u1 = await (await candClient.PostAsync("/api/resume/upload", f1)).Content.ReadFromJsonAsync<ResumeUploadResultDto>(JsonOptions);

        using var f2 = new MultipartFormDataContent();
        f2.Add(new ByteArrayContent(BuildMinimalPdf("Priya v2 C# ASP.NET Core SQL Azure")), "file", "v2.pdf");
        var u2 = await (await candClient.PostAsync("/api/resume/upload", f2)).Content.ReadFromJsonAsync<ResumeUploadResultDto>(JsonOptions);

        Assert.Equal(u1!.CandidateId, u2!.CandidateId); // Updated in place — no duplicate!
        var versions = await candClient.GetFromJsonAsync<List<ResumeVersionDto>>("/api/resume/me", JsonOptions);
        Assert.Equal(2, versions!.Count);
        Assert.Equal(u2.ResumeId, versions.First(v => v.IsActive).Id);

        // Switch active resume back to v1 + test inline preview header
        Assert.Equal(HttpStatusCode.OK, (await candClient.PutAsync($"/api/resume/{u1.ResumeId}/activate", null)).StatusCode);
        var previewRes = await candClient.GetAsync($"/api/resume/{u1.ResumeId}/download?inline=true");
        Assert.Equal(HttpStatusCode.OK, previewRes.StatusCode);
        Assert.Contains("inline", previewRes.Content.Headers.ContentDisposition?.ToString() ?? "");

        // Pillar 1: Inline Profile Editing (CRUD)
        var editRes = await candClient.PutAsJsonAsync("/api/candidate/me", new UpdateCandidateProfileDto
        {
            FullName = "Priya Nair Updated",
            Email = "priya.updated@example.com",
            Phone = "+91 90000 11111",
            Location = "Bengaluru",
            Headline = "Principal .NET Architect",
            TotalYearsExperience = 8,
            Skills = new()
            {
                new CandidateSkillDto("C#", SkillCategory.Technical, 8, SkillProficiency.Expert),
                new CandidateSkillDto("ASP.NET Core", SkillCategory.Technical, 6, SkillProficiency.Expert),
                new CandidateSkillDto("SQL", SkillCategory.Technical, 6, SkillProficiency.Intermediate),
                new CandidateSkillDto("Azure", SkillCategory.Tool, 5, SkillProficiency.Intermediate)
            },
            Experiences = new() { new CandidateExperienceDto("Contoso", "Architect", 5, "Designed cloud APIs") },
            Education = new() { new CandidateEducationDto("IIT", "M.Tech", "CS", 2018) },
            Certifications = new() { new CandidateCertificationDto("AZ-305", "Microsoft", 2024) }
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, editRes.StatusCode);
        var updated = await editRes.Content.ReadFromJsonAsync<CandidateDto>(JsonOptions);
        Assert.Equal("Principal .NET Architect", updated!.Headline);
        Assert.Equal(SkillProficiency.Expert, updated.SkillDetails.First(s => s.Name == "C#").Proficiency);

        // Pillar 2: One-Click Apply + Duplicate 409 + Recruiter Status Update
        var applyRes = await candClient.PostAsJsonAsync("/api/application/apply", new ApplyJobRequestDto(jd!.Id), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, applyRes.StatusCode);
        var app = await applyRes.Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions);
        Assert.Equal(ApplicationStatus.Applied, app!.Status);

        var dupApply = await candClient.PostAsJsonAsync("/api/application/apply", new ApplyJobRequestDto(jd.Id), JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, dupApply.StatusCode);

        var patchRes = await adminClient.PatchAsJsonAsync($"/api/application/{app.Id}/status",
            new UpdateApplicationStatusRequestDto(ApplicationStatus.Shortlisted, "Top fit"), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, patchRes.StatusCode);

        var myApps = await candClient.GetFromJsonAsync<List<JobApplicationDto>>("/api/application/me", JsonOptions);
        Assert.Single(myApps!);
        Assert.Equal(ApplicationStatus.Shortlisted, myApps![0].Status);
        Assert.Equal(2, myApps[0].StatusHistory.Count);

        // Pillar 3: AI Career Coach (resume tips, practice questions, answer feedback)
        var tipsRes = await candClient.PostAsync($"/api/coach/resume-tips/{jd.Id}", null);
        Assert.Equal(HttpStatusCode.OK, tipsRes.StatusCode);
        var tips = await tipsRes.Content.ReadFromJsonAsync<ResumeTipsResultDto>(JsonOptions);
        Assert.False(tips!.UsedAiFallback);
        Assert.Equal(88, tips.AtsReadinessScore);
        Assert.Contains("Kubernetes", tips.MissingKeywords);

        var qRes = await candClient.PostAsync($"/api/coach/interview-questions/{jd.Id}", null);
        Assert.Equal(HttpStatusCode.OK, qRes.StatusCode);
        var kit = await qRes.Content.ReadFromJsonAsync<InterviewKitDto>(JsonOptions);
        Assert.NotEmpty(kit!.Questions);

        var fbRes = await candClient.PostAsJsonAsync("/api/coach/interview-feedback",
            new InterviewFeedbackRequestDto(jd.Id, kit.Questions[0].Text, "Use circuit breakers and autoscaling."), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, fbRes.StatusCode);
        var fb = await fbRes.Content.ReadFromJsonAsync<InterviewFeedbackResultDto>(JsonOptions);
        Assert.Equal(9, fb!.Score);
    }

    [Fact]
    public async Task ProfilePolishAndPrivacy_EndToEnd()
    {
        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        var jd = await (await adminClient.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto
        {
            Title = "Senior .NET Engineer",
            Department = "Core",
            MinYearsExperience = 4,
            RawText = "C#, ASP.NET Core, SQL, Azure, Docker",
            RequiredSkills = new() { "C#", "ASP.NET Core", "SQL", "Azure" },
            PreferredSkills = new() { "Docker" }
        })).Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions);

        // Register candidate & upload resume
        var reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("polish_cand", "OldPass123!", "Polish Cand", "pol@test.local"));
        var auth = await reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var candClient = _factory.CreateClient();
        candClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(BuildMinimalPdf("Priya Nair C# ASP.NET Core SQL Azure Docker")), "file", "priya.pdf");
        Assert.Equal(HttpStatusCode.OK, (await candClient.PostAsync("/api/resume/upload", form)).StatusCode);

        // Reject unsafe social URL -> 400
        var badUrlRes = await candClient.PutAsJsonAsync("/api/candidate/me", new UpdateCandidateProfileDto
        {
            FullName = "Priya Nair",
            SocialLinks = new SocialLinksDto(GitHubUrl: "javascript:alert(1)")
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badUrlRes.StatusCode);

        // Save valid social links + job preferences
        var saveProfileRes = await candClient.PutAsJsonAsync("/api/candidate/me", new UpdateCandidateProfileDto
        {
            FullName = "Priya Nair",
            Email = "priya@example.com",
            Headline = "Cloud Backend Engineer",
            TotalYearsExperience = 6,
            SocialLinks = new SocialLinksDto("https://github.com/priya", "https://linkedin.com/in/priya", "https://priya.dev"),
            JobPreferences = new JobPreferencesDto(WorkMode.Hybrid, "Backend, Architect", "Bengaluru", "15 days", "25-35 LPA", OpenToWork: true),
            Skills = new()
            {
                new CandidateSkillDto("C#", SkillCategory.Technical, 6, SkillProficiency.Expert),
                new CandidateSkillDto("ASP.NET Core", SkillCategory.Technical, 5, SkillProficiency.Expert),
                new CandidateSkillDto("SQL", SkillCategory.Technical, 5, SkillProficiency.Intermediate),
                new CandidateSkillDto("Azure", SkillCategory.Tool, 4, SkillProficiency.Intermediate),
                new CandidateSkillDto("Docker", SkillCategory.Tool, 3, SkillProficiency.Intermediate)
            }
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, saveProfileRes.StatusCode);
        var savedProfile = await saveProfileRes.Content.ReadFromJsonAsync<CandidateDto>(JsonOptions);
        Assert.Equal("https://github.com/priya", savedProfile!.SocialLinks.GitHubUrl);
        Assert.Equal(WorkMode.Hybrid, savedProfile.JobPreferences.PreferredWorkMode);
        Assert.True(savedProfile.JobPreferences.OpenToWork);

        // Save & Unsave bookmark
        Assert.Equal(HttpStatusCode.OK, (await candClient.PostAsync($"/api/jobdescription/{jd!.Id}/save", null)).StatusCode);
        var m1 = await candClient.GetFromJsonAsync<List<JobMatchPreviewDto>>("/api/jobdescription/matches", JsonOptions);
        Assert.True(m1!.First(x => x.Job.Id == jd.Id).IsSaved);

        Assert.Equal(HttpStatusCode.OK, (await candClient.DeleteAsync($"/api/jobdescription/{jd.Id}/save")).StatusCode);
        var m2 = await candClient.GetFromJsonAsync<List<JobMatchPreviewDto>>("/api/jobdescription/matches", JsonOptions);
        Assert.False(m2!.First(x => x.Job.Id == jd.Id).IsSaved);

        // Apply + update status so Notification Feed has Match + Application + Resume items
        var app = await (await candClient.PostAsJsonAsync("/api/application/apply", new ApplyJobRequestDto(jd.Id), JsonOptions))
            .Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions);
        await adminClient.PatchAsJsonAsync($"/api/application/{app!.Id}/status",
            new UpdateApplicationStatusRequestDto(ApplicationStatus.Shortlisted), JsonOptions);

        var notifs = await candClient.GetFromJsonAsync<List<NotificationItemDto>>("/api/candidate/me/notifications", JsonOptions);
        Assert.Contains(notifs!, n => n.Kind == "Match");
        Assert.Contains(notifs!, n => n.Kind == "Application" && n.Message.Contains("Shortlisted"));
        Assert.Contains(notifs!, n => n.Kind == "Resume");

        // Change password
        var badPw = await candClient.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequestDto("WrongOld!", "NewPass123!"));
        Assert.Equal(HttpStatusCode.BadRequest, badPw.StatusCode);

        var goodPw = await candClient.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequestDto("OldPass123!", "NewPass123!"));
        Assert.Equal(HttpStatusCode.OK, goodPw.StatusCode);

        var oldLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto("polish_cand", "OldPass123!"));
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        var newLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto("polish_cand", "NewPass123!"));
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);

        // GDPR JSON export
        var expRes = await candClient.GetAsync("/api/candidate/me/export");
        Assert.Equal(HttpStatusCode.OK, expRes.StatusCode);
        Assert.Equal("application/json", expRes.Content.Headers.ContentType?.MediaType);
        var expJson = await expRes.Content.ReadAsStringAsync();
        Assert.Contains("https://github.com/priya", expJson);
        Assert.Contains("Shortlisted", expJson);

        // GDPR Delete
        Assert.Equal(HttpStatusCode.OK, (await candClient.DeleteAsync("/api/candidate/me")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await candClient.GetAsync("/api/candidate/me")).StatusCode);
    }

    [Fact]
    public async Task RecruiterResumeLibrarySearchCompareAndNotes_EndToEnd()
    {
        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        // Register candidate & upload a resume
        var reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("batch2_cand", "Password123!", "Batch Two Cand", "b2@test.local"));
        var auth = await reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var candClient = _factory.CreateClient();
        candClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(BuildMinimalPdf("Priya Nair Senior C# ASP.NET Core Azure Kubernetes architect")), "file", "priya_arch.pdf");
        var upload = await (await candClient.PostAsync("/api/resume/upload", form))
            .Content.ReadFromJsonAsync<ResumeUploadResultDto>(JsonOptions);
        Assert.NotNull(upload);

        // 1. Resume Library: keyword search with snippet + authorization check
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/resume")).StatusCode);
        var lib = await adminClient.GetFromJsonAsync<List<ResumeLibraryItemDto>>("/api/resume?q=Kubernetes&status=Active", JsonOptions);
        Assert.NotNull(lib);
        var hit = Assert.Single(lib!);
        Assert.Equal(upload!.ResumeId, hit.Id);
        Assert.Contains("Kubernetes", hit.Snippet ?? "", StringComparison.OrdinalIgnoreCase);

        // 2. Re-process endpoint
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.PostAsync($"/api/resume/{upload.ResumeId}/reprocess", null)).StatusCode);
        var reprocessRes = await adminClient.PostAsync($"/api/resume/{upload.ResumeId}/reprocess", null);
        Assert.Equal(HttpStatusCode.OK, reprocessRes.StatusCode);
        var reprocessed = await reprocessRes.Content.ReadFromJsonAsync<ResumeUploadResultDto>(JsonOptions);
        Assert.Equal(ResumeStatus.Embedded, reprocessed!.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.PostAsync($"/api/resume/{Guid.NewGuid()}/reprocess", null)).StatusCode);

        // 3. Natural-language AI semantic search
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/candidate/search?q=Azure")).StatusCode);
        var searchHits = await adminClient.GetFromJsonAsync<List<CandidateSearchHitDto>>("/api/candidate/search?q=Azure%20Kubernetes%20architect", JsonOptions);
        Assert.NotNull(searchHits);
        Assert.Contains(searchHits!, h => h.Candidate.Id == upload.CandidateId && h.Score > 0);

        // 4. Private recruiter ratings, tags & notes + strict candidate isolation
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync($"/api/candidate/{upload.CandidateId}/review")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/candidate/reviews")).StatusCode);

        var putReviewRes = await adminClient.PutAsJsonAsync($"/api/candidate/{upload.CandidateId}/review",
            new UpdateRecruiterReviewRequestDto(5, new[] { "Top Pick", "Azure Expert", "top pick" }), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putReviewRes.StatusCode);
        var rev = await putReviewRes.Content.ReadFromJsonAsync<RecruiterCandidateReviewDto>(JsonOptions);
        Assert.Equal(5, rev!.StarRating);
        Assert.Equal(2, rev.Tags.Count);

        var noteRes = await adminClient.PostAsJsonAsync($"/api/candidate/{upload.CandidateId}/notes",
            new AddRecruiterNoteRequestDto("CONFIDENTIAL_NOTE_XYZ: Strong system design."), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, noteRes.StatusCode);
        var revWithNote = await noteRes.Content.ReadFromJsonAsync<RecruiterCandidateReviewDto>(JsonOptions);
        Assert.Single(revWithNote!.Notes);
        var noteId = revWithNote.Notes[0].Id;

        var allReviews = await adminClient.GetFromJsonAsync<List<RecruiterCandidateReviewDto>>("/api/candidate/reviews", JsonOptions);
        Assert.Contains(allReviews!, r => r.CandidateId == upload.CandidateId && r.StarRating == 5);

        // CRITICAL privacy check: candidate endpoints and GDPR export MUST NOT contain private notes/ratings/tags!
        var meJson = await (await candClient.GetAsync("/api/candidate/me")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("CONFIDENTIAL_NOTE_XYZ", meJson);
        Assert.DoesNotContain("Top Pick", meJson);

        var exportJson = await (await candClient.GetAsync("/api/candidate/me/export")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("CONFIDENTIAL_NOTE_XYZ", exportJson);
        Assert.DoesNotContain("Top Pick", exportJson);

        // Delete private note
        var delNoteRes = await adminClient.DeleteAsync($"/api/candidate/{upload.CandidateId}/notes/{noteId}");
        Assert.Equal(HttpStatusCode.OK, delNoteRes.StatusCode);
        var afterDel = await delNoteRes.Content.ReadFromJsonAsync<RecruiterCandidateReviewDto>(JsonOptions);
        Assert.Empty(afterDel!.Notes);
    }

    [Fact]
    public async Task RecruiterWorkflowUpgrades_EndToEnd()
    {
        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        // 1. AI JD Generator (uses FakeLlm or fallback cleanly)
        var genRes = await adminClient.PostAsJsonAsync("/api/jobdescription/generate",
            new GenerateJobDescriptionRequestDto("Senior .NET engineer, 5 yrs, C#, Azure, Docker"));
        Assert.Equal(HttpStatusCode.OK, genRes.StatusCode);
        var draft = await genRes.Content.ReadFromJsonAsync<GenerateJobDescriptionResponseDto>(JsonOptions);
        Assert.NotNull(draft);
        Assert.False(string.IsNullOrWhiteSpace(draft!.Title));
        Assert.False(string.IsNullOrWhiteSpace(draft.RawText));

        // 2. Create JD, register candidate & apply
        var jd = await (await adminClient.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto
        {
            Title = "Workflow Test Engineer",
            Department = "Platform",
            MinYearsExperience = 3,
            RawText = "C#, SQL, Azure",
            RequiredSkills = new() { "C#", "SQL" },
            PreferredSkills = new() { "Azure" }
        })).Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions);

        var reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("wf_cand", "Password123!", "Workflow Cand", "wf@test.local"));
        var auth = await reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var candClient = _factory.CreateClient();
        candClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(BuildMinimalPdf("Asha Workflow C# SQL Azure")), "file", "asha_wf.pdf");
        Assert.Equal(HttpStatusCode.OK, (await candClient.PostAsync("/api/resume/upload", form)).StatusCode);

        // Bookmark + apply
        Assert.Equal(HttpStatusCode.OK, (await candClient.PostAsync($"/api/jobdescription/{jd!.Id}/save", null)).StatusCode);
        var app = await (await candClient.PostAsJsonAsync("/api/application/apply", new ApplyJobRequestDto(jd.Id), JsonOptions))
            .Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions);

        // 3. Evaluate with AppliedOnly = true + saved ranking bundle + shortlist + CSV export
        var evalRes = await adminClient.PostAsJsonAsync("/api/matching/evaluate", new EvaluateCandidatesRequestDto
        {
            JobDescriptionId = jd.Id,
            AppliedOnly = true,
            InterviewShortlistSize = 1
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, evalRes.StatusCode);

        var bundleRes = await adminClient.GetAsync($"/api/ranking/job/{jd.Id}/bundle");
        Assert.Equal(HttpStatusCode.OK, bundleRes.StatusCode);
        var bundle = await bundleRes.Content.ReadFromJsonAsync<SavedRankingBundleDto>(JsonOptions);
        Assert.Single(bundle!.Ranking.Candidates);

        var stats = await adminClient.GetFromJsonAsync<List<JobDescriptionStatsDto>>("/api/jobdescription/stats", JsonOptions);
        var jdStat = stats!.First(s => s.JobId == jd.Id);
        Assert.Equal(1, jdStat.ApplicantCount);
        Assert.Equal(1, jdStat.SavedCount);
        Assert.True(jdStat.IsRanked);

        var shortlistRes = await adminClient.PostAsJsonAsync($"/api/ranking/job/{jd.Id}/shortlist",
            new ShortlistTopCandidatesRequestDto(1), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, shortlistRes.StatusCode);
        var shortlisted = await shortlistRes.Content.ReadFromJsonAsync<List<JobApplicationDto>>(JsonOptions);
        Assert.Equal(ApplicationStatus.Shortlisted, shortlisted![0].Status);

        var csvRes = await adminClient.GetAsync($"/api/ranking/job/{jd.Id}/export");
        Assert.Equal(HttpStatusCode.OK, csvRes.StatusCode);
        Assert.Equal("text/csv", csvRes.Content.Headers.ContentType?.MediaType);
        var csvText = await csvRes.Content.ReadAsStringAsync();
        Assert.Contains("Rank,Candidate,Score", csvText);

        // 4. Bulk application status update
        var bulkRes = await adminClient.PostAsJsonAsync("/api/application/bulk-status",
            new BulkUpdateApplicationStatusRequestDto(new[] { app!.Id }, ApplicationStatus.Interview, "Batch move"), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, bulkRes.StatusCode);
        var bulkUpdated = await bulkRes.Content.ReadFromJsonAsync<List<JobApplicationDto>>(JsonOptions);
        Assert.Equal(ApplicationStatus.Interview, bulkUpdated![0].Status);

        // 5. JD Edit, Close (hidden from candidate & blocks apply), Reopen & Delete
        var editRes = await adminClient.PutAsJsonAsync($"/api/jobdescription/{jd.Id}", new UpdateJobDescriptionDto
        {
            Title = "Updated Workflow Engineer",
            Department = "Core",
            MinYearsExperience = 4,
            RawText = "Updated text",
            RequiredSkills = new() { "C#", "Azure" },
            PreferredSkills = new() { "Docker" }
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, editRes.StatusCode);
        Assert.Equal("Updated Workflow Engineer", (await editRes.Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions))!.Title);

        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync($"/api/jobdescription/{jd.Id}/status", new SetJobStatusRequestDto(false), JsonOptions)).StatusCode);
        var candMatches = await candClient.GetFromJsonAsync<List<JobMatchPreviewDto>>("/api/jobdescription/matches", JsonOptions);
        Assert.DoesNotContain(candMatches!, m => m.Job.Id == jd.Id);

        // Reopen then delete
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PatchAsJsonAsync($"/api/jobdescription/{jd.Id}/status", new SetJobStatusRequestDto(true), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.DeleteAsync($"/api/jobdescription/{jd.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/jobdescription/{jd.Id}")).StatusCode);
    }

    [Fact]
    public async Task AdminAuditExplorerAndTrace_EndToEnd()
    {
        // Trigger a LoginFailed event (ensure secret password is NEVER logged!)
        const string badSecret = "NeverLogThisPassword!99";
        var badLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto("admin", badSecret));
        Assert.Equal(HttpStatusCode.Unauthorized, badLogin.StatusCode);

        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        // Register a non-admin candidate to assert strict 403 enforcement
        var reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("audit_cand", "Password123!", "Audit Cand", "ac@test.local"));
        var auth = await reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var candClient = _factory.CreateClient();
        candClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);

        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/audit/search")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/audit/facets")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/audit/trace?actor=admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/audit/export?format=csv")).StatusCode);

        // 1. Search FailuresOnly -> sees LoginFailed without leaking password
        var failPage = await adminClient.GetFromJsonAsync<AuditPageDto>("/api/audit/search?failuresOnly=true&page=1&pageSize=20", JsonOptions);
        Assert.NotNull(failPage);
        Assert.Contains(failPage!.Items, e => e.Action == "LoginFailed" && e.Actor == "admin");
        var failJson = await (await adminClient.GetAsync("/api/audit/search?failuresOnly=true")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(badSecret, failJson);

        // 2. Facets return actions, entity types, and recent entity chips
        var facets = await adminClient.GetFromJsonAsync<AuditFacetsDto>("/api/audit/facets", JsonOptions);
        Assert.Contains("LoginFailed", facets!.Actions);
        Assert.Contains("AppUser", facets.EntityTypes);

        // 3. Entity Trace returns chronological timeline
        var trace = await adminClient.GetFromJsonAsync<List<AuditEntryDto>>("/api/audit/trace?entityType=AppUser&entityId=admin", JsonOptions);
        Assert.NotNull(trace);
        Assert.True(trace!.Count >= 2);
        Assert.Contains(trace, e => e.Action == "LoginFailed");
        Assert.Contains(trace, e => e.Action == "UserLoggedIn");

        // 4. Export CSV & JSON
        var csvRes = await adminClient.GetAsync("/api/audit/export?format=csv&failuresOnly=true");
        Assert.Equal(HttpStatusCode.OK, csvRes.StatusCode);
        Assert.Equal("text/csv", csvRes.Content.Headers.ContentType?.MediaType);
        Assert.Contains("TimestampUtc,Actor,Action", await csvRes.Content.ReadAsStringAsync());

        var jsonRes = await adminClient.GetAsync("/api/audit/export?format=json&failuresOnly=true");
        Assert.Equal(HttpStatusCode.OK, jsonRes.StatusCode);
        Assert.Equal("application/json", jsonRes.Content.Headers.ContentType?.MediaType);
        var expText = await jsonRes.Content.ReadAsStringAsync();
        Assert.Contains("LoginFailed", expText);
        Assert.DoesNotContain(badSecret, expText);
    }

    [Fact]
    public async Task AdminUsersRolesAndSecurity_EndToEnd()
    {
        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        // Register a candidate & verify 403 on all /api/admin/users endpoints
        var reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("sec_user", "Pass1234!", "Sec User", "sec@test.local"));
        Assert.Equal(HttpStatusCode.OK, reg.StatusCode);
        var candAuth = await reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var candClient = _factory.CreateClient();
        candClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", candAuth!.Token);

        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/admin/users/security-events")).StatusCode);

        // Trigger a failed login for sec_user
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto("sec_user", "WrongPass!"))).StatusCode);

        // Directory lists users with derived failed login count & filters by tab
        var allUsers = await adminClient.GetFromJsonAsync<List<AdminUserSummaryDto>>("/api/admin/users", JsonOptions);
        var secSummary = allUsers!.First(u => u.Username == "sec_user");
        Assert.Equal(1, secSummary.FailedLoginCount);
        Assert.False(secSummary.IsDisabled);

        var staffOnly = await adminClient.GetFromJsonAsync<List<AdminUserSummaryDto>>("/api/admin/users?tab=staff", JsonOptions);
        Assert.Contains(staffOnly!, u => u.Username == "admin");
        Assert.DoesNotContain(staffOnly!, u => u.Username == "sec_user");

        // Self-lockout guards: admin cannot disable themselves or strip own Admin role
        Assert.Equal(HttpStatusCode.BadRequest,
            (await adminClient.PatchAsJsonAsync("/api/admin/users/admin/status", new SetUserStatusRequestDto(true), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await adminClient.PutAsJsonAsync("/api/admin/users/admin/roles", new UpdateUserRolesRequestDto(new[] { "Recruiter" }), JsonOptions)).StatusCode);

        // Promote sec_user to Recruiter
        var roleRes = await adminClient.PutAsJsonAsync("/api/admin/users/sec_user/roles",
            new UpdateUserRolesRequestDto(new[] { "Recruiter" }), JsonOptions);
        Assert.Equal(HttpStatusCode.OK, roleRes.StatusCode);

        // Disable sec_user -> login immediately blocked with 403
        Assert.Equal(HttpStatusCode.OK,
            (await adminClient.PatchAsJsonAsync("/api/admin/users/sec_user/status", new SetUserStatusRequestDto(true), JsonOptions)).StatusCode);
        var blockedLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto("sec_user", "Pass1234!"));
        Assert.Equal(HttpStatusCode.Forbidden, blockedLogin.StatusCode);

        var disabledTab = await adminClient.GetFromJsonAsync<List<AdminUserSummaryDto>>("/api/admin/users?tab=disabled", JsonOptions);
        Assert.Contains(disabledTab!, u => u.Username == "sec_user");

        // Re-enable & reset password (must NEVER leak temp password in audit log)
        const string tempPass = "TempResetSecret!77";
        Assert.Equal(HttpStatusCode.OK,
            (await adminClient.PatchAsJsonAsync("/api/admin/users/sec_user/status", new SetUserStatusRequestDto(false), JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await adminClient.PostAsJsonAsync("/api/admin/users/sec_user/reset-password", new AdminResetPasswordRequestDto(tempPass), JsonOptions)).StatusCode);

        var newLogin = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto("sec_user", tempPass));
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
        var newAuth = await newLogin.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        Assert.Contains("Recruiter", newAuth!.Roles);

        // Security events contain all actions and NO password leakage
        var eventsJson = await (await adminClient.GetAsync("/api/admin/users/security-events")).Content.ReadAsStringAsync();
        Assert.Contains("UserRolesUpdated", eventsJson);
        Assert.Contains("UserDisabled", eventsJson);
        Assert.Contains("UserEnabled", eventsJson);
        Assert.Contains("PasswordResetByAdmin", eventsJson);
        Assert.Contains("LoginFailed", eventsJson);
        Assert.DoesNotContain(tempPass, eventsJson);
    }

    [Fact]
    public async Task AdminSystemObservabilityAndBackup_EndToEnd()
    {
        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        // Register candidate and ensure 403 for non-admins
        var reg = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("sys_cand", "Pass1234!", "Sys Cand", "sc@test.local"));
        var auth = await reg.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var candClient = _factory.CreateClient();
        candClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);

        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/admin/system/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.PostAsync("/api/admin/system/test-ai", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.PostAsync("/api/admin/system/rebuild-embeddings", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await candClient.GetAsync("/api/admin/system/backup")).StatusCode);

        // 1. Overview (verify NO apiKey leakage and all 13 table counts present)
        var overviewRes = await adminClient.GetAsync("/api/admin/system/overview");
        Assert.Equal(HttpStatusCode.OK, overviewRes.StatusCode);
        var overviewJson = await overviewRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain("apiKey", overviewJson, StringComparison.OrdinalIgnoreCase);

        var overview = await overviewRes.Content.ReadFromJsonAsync<SystemObservabilityOverviewDto>(JsonOptions);
        Assert.NotNull(overview);
        Assert.Equal(13, overview!.Storage.TableCounts.Count);
        Assert.Equal(14, overview.ActivityTimeline.Count);

        // 2. Test AI Connection
        var testAiRes = await adminClient.PostAsync("/api/admin/system/test-ai", null);
        Assert.Equal(HttpStatusCode.OK, testAiRes.StatusCode);
        var testAi = await testAiRes.Content.ReadFromJsonAsync<AiConnectionTestResultDto>(JsonOptions);
        Assert.NotNull(testAi);

        // 3. Rebuild missing embeddings
        var rebuildRes = await adminClient.PostAsync("/api/admin/system/rebuild-embeddings", null);
        Assert.Equal(HttpStatusCode.OK, rebuildRes.StatusCode);
        var rebuild = await rebuildRes.Content.ReadFromJsonAsync<RebuildEmbeddingsResultDto>(JsonOptions);
        Assert.NotNull(rebuild);

        // 4. SQLite DB Backup download returns real SQLite header ("SQLite format 3")
        var backupRes = await adminClient.GetAsync("/api/admin/system/backup");
        Assert.Equal(HttpStatusCode.OK, backupRes.StatusCode);
        var backupBytes = await backupRes.Content.ReadAsByteArrayAsync();
        var header = Encoding.ASCII.GetString(backupBytes.Take(15).ToArray());
        Assert.Equal("SQLite format 3", header);
    }

    [Fact]
    public async Task InterviewSchedulingAndIcsInvite_EndToEnd()
    {
        var admin = await LoginAsync(_client, "admin", "Admin@12345");
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

        var jd = await (await adminClient.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto
        {
            Title = "Staff Platform Engineer",
            Department = "Platform",
            MinYearsExperience = 5,
            RawText = "C# ASP.NET Core Azure",
            RequiredSkills = new() { "C#", "ASP.NET Core" }
        })).Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions);

        // Candidate 1 registers, uploads resume, applies
        var c1Auth = await (await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("iv_cand1", "Pass1234!", "IV Cand 1", "iv1@test.local")))
            .Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var c1Client = _factory.CreateClient();
        c1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", c1Auth!.Token);

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(BuildMinimalPdf("Priya Nair C# ASP.NET Core")), "file", "iv.pdf");
        Assert.Equal(HttpStatusCode.OK, (await c1Client.PostAsync("/api/resume/upload", form)).StatusCode);

        var app = await (await c1Client.PostAsJsonAsync("/api/application/apply",
            new ApplyJobRequestDto(jd!.Id), JsonOptions)).Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions);

        // Candidate 2 (different user)
        var c2Auth = await (await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequestDto("iv_cand2", "Pass1234!", "IV Cand 2", "iv2@test.local")))
            .Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions);
        using var c2Client = _factory.CreateClient();
        c2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", c2Auth!.Token);

        // Candidate cannot schedule interview (403)
        var slot = new DateTimeOffset(2026, 12, 30, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await c1Client.PutAsJsonAsync($"/api/application/{app!.Id}/interview",
                new ScheduleInterviewRequestDto(slot, 45, "Video", "https://meet.example.com/123"), JsonOptions)).StatusCode);

        // Recruiter rejects unsafe javascript: link (400)
        Assert.Equal(HttpStatusCode.BadRequest,
            (await adminClient.PutAsJsonAsync($"/api/application/{app.Id}/interview",
                new ScheduleInterviewRequestDto(slot, 45, "Video", "javascript:alert(1)"), JsonOptions)).StatusCode);

        // Recruiter schedules valid interview -> auto-moves status to Interview
        var schedRes = await adminClient.PutAsJsonAsync($"/api/application/{app.Id}/interview",
            new ScheduleInterviewRequestDto(slot, 60, "Video", "https://meet.example.com/staff-iv", "Alex Rivera", "System design"),
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, schedRes.StatusCode);
        var scheduled = await schedRes.Content.ReadFromJsonAsync<JobApplicationDto>(JsonOptions);
        Assert.Equal(ApplicationStatus.Interview, scheduled!.Status);
        Assert.NotNull(scheduled.ScheduledInterview);
        Assert.Equal("Alex Rivera", scheduled.ScheduledInterview!.InterviewerName);

        // Candidate sees Interview notification & downloads .ics invite
        var notifs = await c1Client.GetFromJsonAsync<List<NotificationItemDto>>("/api/candidate/me/notifications", JsonOptions);
        Assert.Contains(notifs!, n => n.Kind == "Interview" && n.Message.Contains("Staff Platform Engineer"));

        var icsRes = await c1Client.GetAsync($"/api/application/{app.Id}/interview.ics");
        Assert.Equal(HttpStatusCode.OK, icsRes.StatusCode);
        Assert.Equal("text/calendar", icsRes.Content.Headers.ContentType?.MediaType);
        var icsText = await icsRes.Content.ReadAsStringAsync();
        Assert.Contains("BEGIN:VCALENDAR", icsText);
        Assert.Contains("DTSTART:20261230T150000Z", icsText);
        Assert.Contains("DTEND:20261230T160000Z", icsText);

        // Other candidate cannot download another candidate's .ics (403)
        Assert.Equal(HttpStatusCode.Forbidden, (await c2Client.GetAsync($"/api/application/{app.Id}/interview.ics")).StatusCode);

        // Recruiter cancels interview -> .ics returns 404
        Assert.Equal(HttpStatusCode.OK, (await adminClient.DeleteAsync($"/api/application/{app.Id}/interview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c1Client.GetAsync($"/api/application/{app.Id}/interview.ics")).StatusCode);
    }

    [Fact]
    public async Task RateLimiting_EnforcesAuthLimitWith429()
    {
        HttpStatusCode lastStatus = HttpStatusCode.OK;
        string lastBody = string.Empty;
        for (var i = 0; i < 12; i++)
        {
            var res = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto("nonexistent_rl", "badpass"));
            lastStatus = res.StatusCode;
            lastBody = await res.Content.ReadAsStringAsync();
            if (lastStatus == HttpStatusCode.TooManyRequests)
            {
                break;
            }
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, lastStatus);
        Assert.Contains("Too many requests", lastBody);
    }

    [Fact]
    public async Task Persistence_SurvivesFullServerRestart()
    {
        var sharedDb = Path.Combine(Path.GetTempPath(), $"ira_restart_{Guid.NewGuid():N}.db");
        try
        {
            Guid jobId;
            using (var firstFactory = new ApiWebApplicationFactory(sharedDb))
            using (var c1 = firstFactory.CreateClient())
            {
                var admin = await LoginAsync(c1, "admin", "Admin@12345");
                c1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);

                var reg = await c1.PostAsJsonAsync("/api/auth/register",
                    new RegisterRequestDto("persist_user", "Password123!", "Persist User", "p@test.local"));
                Assert.Equal(HttpStatusCode.OK, reg.StatusCode);

                var jdRes = await c1.PostAsJsonAsync("/api/jobdescription", new CreateJobDescriptionDto
                {
                    Title = "Durable Engineer",
                    RawText = "C# and SQLite",
                    RequiredSkills = new() { "C#" }
                });
                jobId = (await jdRes.Content.ReadFromJsonAsync<JobDescriptionDto>(JsonOptions))!.Id;
            }

            // Brand-new host pointing at the same SQLite database file
            using (var secondFactory = new ApiWebApplicationFactory(sharedDb))
            using (var c2 = secondFactory.CreateClient())
            {
                var user = await LoginAsync(c2, "persist_user", "Password123!");
                c2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.Token);

                var jobs = await c2.GetFromJsonAsync<List<JobDescriptionDto>>("/api/jobdescription", JsonOptions);
                Assert.NotNull(jobs);
                Assert.Contains(jobs!, j => j.Id == jobId && j.Title == "Durable Engineer");
            }
        }
        finally
        {
            try { if (File.Exists(sharedDb)) File.Delete(sharedDb); } catch { }
        }
    }

    private static async Task<AuthResultDto> LoginAsync(HttpClient client, string username, string password)
    {
        var res = await client.PostAsJsonAsync("/api/auth/login", new LoginRequestDto(username, password));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<AuthResultDto>(JsonOptions))!;
    }

    private static byte[] BuildMinimalPdf(string text)
    {
        var esc = text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        var stream = $"BT /F1 12 Tf 72 720 Td ({esc}) Tj ET";
        var objs = new[]
        {
            "1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n",
            "2 0 obj << /Type /Pages /Kids [3 0 R] /Count 1 >> endobj\n",
            "3 0 obj << /Type /Page /Parent 2 0 R /Resources << /Font << /F1 4 0 R >> >> /MediaBox [0 0 612 792] /Contents 5 0 R >> endobj\n",
            "4 0 obj << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> endobj\n",
            $"5 0 obj << /Length {Encoding.ASCII.GetByteCount(stream)} >> stream\n{stream}\nendstream endobj\n"
        };
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        foreach (var o in objs)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(o);
        }
        var xrefPos = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objs.Length + 1}\n0000000000 65535 f \n");
        for (var i = 1; i <= objs.Length; i++) sb.Append($"{offsets[i]:D10} 00000 n \n");
        sb.Append($"trailer << /Size {objs.Length + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        try { if (File.Exists(_factory.DbPath)) File.Delete(_factory.DbPath); } catch { }
        try { if (Directory.Exists(_factory.BlobPath)) Directory.Delete(_factory.BlobPath, true); } catch { }
    }
}
