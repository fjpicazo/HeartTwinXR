import os
import google.generativeai as genai

# Set your API key
genai.configure(api_key="AIzaSyCR1poNLmLzVDhEvcaCrXV_Kl6VitSKV-8")  # use your real key here


model = genai.GenerativeModel("gemini-1.5-flash")

# Example usage
response = model.generate_content("Tell me about heart segmentation in MRI.")
print(response.text)