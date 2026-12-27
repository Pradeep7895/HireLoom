namespace Recruitment.Domain.Enums;

/// <summary>The kind of document that was uploaded into the recruitment pipeline.</summary>
public enum DocumentCategory
{
    CandidateResume,
    JobDescription,
    CompetencyFramework,
    HiringPolicy,
    InterviewGuideline,
    SkillMatrix
}

/// <summary>Where a resume currently sits in the extract/parse/embed/evaluate pipeline.</summary>
public enum ResumeStatus
{
    Uploaded,
    Extracted,
    Parsed,
    Embedded,
    Evaluated,
    Failed
}

/// <summary>Broad grouping a skill falls under.</summary>
public enum SkillCategory
{
    Technical,
    Soft,
    Domain,
    Certification,
    Tool,
    Language
}

/// <summary>Style of an AI-generated interview question.</summary>
public enum QuestionType
{
    Technical,
    Behavioral,
    Situational
}

/// <summary>How hard an interview question is meant to be.</summary>
public enum DifficultyLevel
{
    Easy,
    Medium,
    Hard
}

/// <summary>Hiring verdict produced for a candidate against a specific role.</summary>
public enum RecommendationLevel
{
    StrongReject,
    Reject,
    Consider,
    Shortlist,
    StrongShortlist
}

/// <summary>The specialised AI agents orchestrated during the recruitment workflow.</summary>
public enum AgentRole
{
    ResumeParser,
    JobMatching,
    Interview,
    Reviewer,
    Ranking
}

/// <summary>Self-reported or parsed proficiency level for a candidate skill.</summary>
public enum SkillProficiency
{
    Beginner,
    Intermediate,
    Expert
}

/// <summary>Lifecycle stage of a candidate's application to an open job.</summary>
public enum ApplicationStatus
{
    Applied,
    Screening,
    Shortlisted,
    Interview,
    Offer,
    Rejected
}

/// <summary>Preferred working arrangement for a candidate.</summary>
public enum WorkMode
{
    Remote,
    Hybrid,
    Onsite
}
