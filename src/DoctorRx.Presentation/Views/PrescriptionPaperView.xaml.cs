using System;
using System.Windows;
using System.Windows.Controls;
using DoctorRx.Application.DTOs;

namespace DoctorRx.Presentation.Views;

public partial class PrescriptionPaperView : UserControl
{
    public Border ObservationsBorderElement => ObservationsBorder;
    public Border AdviceBorderElement => AdviceBorder;
    public TextBlock FooterMetadataTextElement => FooterMetadataText;

    public PrescriptionPaperView()
    {
        InitializeComponent();
    }

    public void Populate(PrescriptionDetailDto p)
    {
        if (p.DoctorSnapshot != null)
        {
            ClinicNameText.Text = !string.IsNullOrWhiteSpace(p.DoctorSnapshot.ClinicName) 
                ? p.DoctorSnapshot.ClinicName 
                : string.Empty;

            DoctorNameText.Text = !string.IsNullOrWhiteSpace(p.DoctorSnapshot.DisplayName) 
                ? p.DoctorSnapshot.DisplayName 
                : string.Empty;

            DoctorQualificationText.Text = p.DoctorSnapshot.Qualification;
            DoctorSpecializationText.Text = p.DoctorSnapshot.Specialization;

            var regLabel = p.DoctorSnapshot.SafeRegistrationLabel;
            DoctorRegText.Text = !string.IsNullOrWhiteSpace(p.DoctorSnapshot.RegistrationNumber) 
                ? $"{regLabel}: {p.DoctorSnapshot.RegistrationNumber}" 
                : string.Empty;
        }

        var localTime = p.FinalizedAtUtc.ToLocalTime();
        PrescriptionDateText.Text = $"Issued: {localTime:dd MMM yyyy h:mm tt}";
        PrescriptionNumberText.Text = p.AmendmentNumber > 0
            ? $"Rx # {p.PrescriptionNumber} (Amended #{p.AmendmentNumber})"
            : $"Rx # {p.PrescriptionNumber}";

        if (p.PatientSnapshot != null)
        {
            PatientNameText.Text = p.PatientSnapshot.Name;
            PatientAgeText.Text = p.PatientSnapshot.AgeText;
            PatientGenderText.Text = p.PatientSnapshot.Gender.ToString();
            PatientRecordText.Text = DoctorRx.Application.Services.MedicineInstructionFormatter.FormatRecordNumber(p.PatientId);
        }

        // Omit empty observations / vitals
        if (!string.IsNullOrWhiteSpace(p.ChiefComplaints))
        {
            ChiefComplaintsText.Text = p.ChiefComplaints;
            ObservationsBorder.Visibility = Visibility.Visible;
        }
        else
        {
            ObservationsBorder.Visibility = Visibility.Collapsed;
        }

        MedicinesItemsControl.ItemsSource = p.Items;

        // Omit empty advice & follow-up sections
        bool hasAdvice = !string.IsNullOrWhiteSpace(p.GeneralAdvice);
        bool hasFollowUp = !string.IsNullOrWhiteSpace(p.FollowUpText);

        if (hasAdvice || hasFollowUp)
        {
            AdviceBorder.Visibility = Visibility.Visible;
            if (hasAdvice)
            {
                AdviceText.Text = p.GeneralAdvice;
                AdviceSection.Visibility = Visibility.Visible;
            }
            else
            {
                AdviceSection.Visibility = Visibility.Collapsed;
            }

            if (hasFollowUp)
            {
                FollowUpText.Text = p.FollowUpText;
                FollowUpSection.Visibility = Visibility.Visible;
            }
            else
            {
                FollowUpSection.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            AdviceBorder.Visibility = Visibility.Collapsed;
        }

        // Footer omits "Locked" and UTC; date/time appears once in header
        FooterMetadataText.Text = string.IsNullOrWhiteSpace(p.DoctorSnapshot?.FooterText)
            ? string.Empty
            : p.DoctorSnapshot.FooterText;
    }
}
